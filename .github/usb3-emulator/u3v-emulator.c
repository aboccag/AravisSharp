/* An emulated USB3 Vision camera, for the tests of the patches in patches/aravis/ (#39).
 *
 * Loaded with LD_PRELOAD, it replaces the functions of libusb that Aravis calls, malloc () and free (). One
 * camera is found, with the serial number EMU0001. It sends frames of U3V_PAYLOAD bytes while the acquisition is on.
 * U3V_XML is the path of its GenICam description.
 *
 * It counts the errors of its host, see u3v_emulator_errors ():
 *   - a payload that would be written outside a live block of memory. It is found, not provoked: the write goes
 *     through process_vm_writev (), which fails on unmapped memory where memcpy () would crash;
 *   - a transfer freed or changed between its submission and its callback. libusb allows it from the callback on.
 * With U3V_LATE_PAYLOAD=1, the callback of the last payload transfer of each frame comes 5 ms after the one of the
 * trailer: libusb does not promise their order.
 *
 * Register addresses and packet layouts come from the sources of Aravis (arvuvcpprivate.h, arvuvspprivate.h). It is
 * enough for Aravis, and no reference for the protocol.
 */
#define _GNU_SOURCE
#include <libusb-1.0/libusb.h>
#include <pthread.h>
#include <stddef.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/uio.h>
#include <unistd.h>

#define CONTROL_IN   0x81
#define CONTROL_OUT  0x01
#define DATA_IN      0x82

#define LEADER_SIZE       52
#define TRAILER_SIZE      28
#define TRAILER_MAX_SIZE  32

/* Where this camera has its tables. SBRM and SIRM are the names of Aravis for them. */
#define MANIFEST     0x20000
#define SBRM         0x30000
#define SIRM         0x40000
#define ACQUISITION  0x50000    /* written by the commands of camera.xml */
#define XML          0x60000
#define XML_MAX_SIZE 0x10000

#define SIRM_CONTROL       (SIRM + 0x04)
#define SIRM_PAYLOAD_SIZE  (SIRM + 0x1c)

static uint8_t registers[0x80000];
static uint64_t payload;
static int late_payload;

/* ---- Errors of the host ---- */

static int errors;

static void
host_error (const char *what)
{
	if (__atomic_add_fetch (&errors, 1, __ATOMIC_SEQ_CST) <= 3)
		fprintf (stderr, "[emulator] %s\n", what);
}

int
u3v_emulator_errors (void)
{
	return __atomic_load_n (&errors, __ATOMIC_SEQ_CST);
}

static int n_late_callbacks;

int
u3v_emulator_late_callbacks (void)
{
	return __atomic_load_n (&n_late_callbacks, __ATOMIC_SEQ_CST);
}

/* ---- The live blocks of memory, 32 KiB and more ---- */

#define MIN_BLOCK 32768
#define MAX_BLOCKS 65536

extern void *__libc_malloc (size_t);
extern void __libc_free (void *);

static struct { uintptr_t start; size_t size; int live; } blocks[MAX_BLOCKS];
static int n_blocks;
static int tracking;
static pthread_spinlock_t blocks_lock;

void *
malloc (size_t size)
{
	void *p = __libc_malloc (size);
	int i;

	if (!tracking || p == NULL || size < MIN_BLOCK)
		return p;

	pthread_spin_lock (&blocks_lock);
	for (i = 0; i < n_blocks && blocks[i].start != (uintptr_t) p; i++);
	if (i < MAX_BLOCKS) {
		blocks[i].start = (uintptr_t) p;
		blocks[i].size = size;
		blocks[i].live = 1;
		if (i == n_blocks)
			n_blocks++;
	}
	pthread_spin_unlock (&blocks_lock);
	return p;
}

void
free (void *p)
{
	int i;

	if (tracking && p != NULL) {
		pthread_spin_lock (&blocks_lock);
		for (i = 0; i < n_blocks; i++)
			if (blocks[i].start == (uintptr_t) p) {
				blocks[i].live = 0;
				break;
			}
		pthread_spin_unlock (&blocks_lock);
	}
	__libc_free (p);
}

static int
is_in_live_block (const void *p, size_t size)
{
	uintptr_t start = (uintptr_t) p;
	int i, found = 0;

	pthread_spin_lock (&blocks_lock);
	for (i = 0; i < n_blocks && !found; i++)
		found = blocks[i].live && start >= blocks[i].start && start + size <= blocks[i].start + blocks[i].size;
	pthread_spin_unlock (&blocks_lock);
	return found;
}

/* ---- Registers ---- */

static void put32 (uint32_t address, uint32_t value) { memcpy (registers + address, &value, 4); }
static void put64 (uint32_t address, uint64_t value) { memcpy (registers + address, &value, 8); }
static uint32_t get32 (uint32_t address) { uint32_t v; memcpy (&v, registers + address, 4); return v; }

static void
setup (void)
{
	const char *size = getenv ("U3V_PAYLOAD"), *xml = getenv ("U3V_XML");
	size_t xml_size;
	FILE *f;

	if (tracking)
		return;
	if (size == NULL || xml == NULL || (f = fopen (xml, "r")) == NULL) {
		fprintf (stderr, "[emulator] set U3V_PAYLOAD and U3V_XML\n");
		_exit (2);
	}
	pthread_spin_init (&blocks_lock, 0);
	payload = strtoull (size, NULL, 0);
	late_payload = getenv ("U3V_LATE_PAYLOAD") != NULL;
	xml_size = fread (registers + XML, 1, XML_MAX_SIZE, f);
	fclose (f);

	strcpy ((char *) registers + 0x004, "Emu");      /* manufacturer */
	strcpy ((char *) registers + 0x044, "Emu");      /* model */
	strcpy ((char *) registers + 0x144, "1");        /* serial number */
	put32 (0x1cc, 200);                              /* maximum response time, ms */
	put64 (0x1d0, MANIFEST);
	put64 (0x1d8, SBRM);
	put64 (MANIFEST, 1);                             /* one entry, the GenICam file */
	put64 (MANIFEST + 0x10, XML);
	put64 (MANIFEST + 0x18, xml_size);
	put32 (SBRM + 0x14, 65536);                      /* maximum size of a command */
	put32 (SBRM + 0x18, 65536);                      /* maximum size of an acknowledge */
	put32 (SBRM + 0x1c, 1);                          /* stream channels */
	put64 (SBRM + 0x20, SIRM);
	put32 (SIRM, 2u << 24);                          /* transfer sizes aligned on 4 bytes */
	put64 (SIRM + 0x08, payload);                    /* required sizes: payload, leader, trailer */
	put32 (SIRM + 0x10, LEADER_SIZE);
	put32 (SIRM + 0x14, TRAILER_MAX_SIZE);
	tracking = 1;
}

/* ---- libusb: one device, always there ---- */

struct libusb_device { int unused; };
struct libusb_device_handle { int unused; };
struct libusb_context { int unused; };

static libusb_device device;
static libusb_device_handle device_handle;
static libusb_context context;

static const struct libusb_endpoint_descriptor control_endpoints[] = {
	{ .bEndpointAddress = CONTROL_IN }, { .bEndpointAddress = CONTROL_OUT }
};
static const struct libusb_endpoint_descriptor data_endpoints[] = { { .bEndpointAddress = DATA_IN } };
static const unsigned char u3v_descriptor[20] = { [11] = 4 };   /* serial number: string 4 */
static const struct libusb_interface_descriptor control_interface = {
	.bInterfaceNumber = 0, .bNumEndpoints = 2, .endpoint = control_endpoints,
	.bInterfaceClass = 0xef, .bInterfaceSubClass = 5, .bInterfaceProtocol = 0,
	.extra = u3v_descriptor, .extra_length = sizeof u3v_descriptor
};
static const struct libusb_interface_descriptor data_interface = {
	.bInterfaceNumber = 1, .bNumEndpoints = 1, .endpoint = data_endpoints,
	.bInterfaceClass = 0xef, .bInterfaceSubClass = 5, .bInterfaceProtocol = 2
};
static const struct libusb_interface interfaces[] = { { &control_interface, 1 }, { &data_interface, 1 } };
static struct libusb_config_descriptor configuration = { .bNumInterfaces = 2, .interface = interfaces };

int
libusb_init (libusb_context **ctx)
{
	setup ();
	if (ctx != NULL)
		*ctx = &context;
	return 0;
}

void libusb_exit (libusb_context *ctx) { (void) ctx; }
const char *libusb_error_name (int code) { return code == 0 ? "LIBUSB_SUCCESS" : "emulated error"; }

ssize_t
libusb_get_device_list (libusb_context *ctx, libusb_device ***list)
{
	(void) ctx;
	*list = calloc (2, sizeof **list);
	(*list)[0] = &device;
	return 1;
}

void libusb_free_device_list (libusb_device **list, int unref) { (void) unref; free (list); }

int
libusb_get_device_descriptor (libusb_device *d, struct libusb_device_descriptor *descriptor)
{
	(void) d;
	memset (descriptor, 0, sizeof *descriptor);
	descriptor->bcdUSB = 0x300;
	descriptor->bDeviceClass = 0xef;
	descriptor->bDeviceSubClass = 2;
	descriptor->bDeviceProtocol = 1;
	descriptor->iManufacturer = 1;
	descriptor->iProduct = 2;
	descriptor->iSerialNumber = 3;
	return 0;
}

int
libusb_get_config_descriptor (libusb_device *d, uint8_t index, struct libusb_config_descriptor **config)
{
	(void) d; (void) index;
	*config = &configuration;
	return 0;
}

void libusb_free_config_descriptor (struct libusb_config_descriptor *config) { (void) config; }

int libusb_open (libusb_device *d, libusb_device_handle **h) { (void) d; *h = &device_handle; return 0; }
void libusb_close (libusb_device_handle *h) { (void) h; }
libusb_device *libusb_get_device (libusb_device_handle *h) { (void) h; return &device; }

int
libusb_get_string_descriptor_ascii (libusb_device_handle *h, uint8_t index, unsigned char *data, int length)
{
	static const char *strings[] = { "", "Emu", "U3V", "1", "EMU0001" };

	(void) h;
	return index < 5 ? snprintf ((char *) data, length, "%s", strings[index]) : LIBUSB_ERROR_NOT_FOUND;
}

int libusb_set_auto_detach_kernel_driver (libusb_device_handle *h, int enable) { (void) h; (void) enable; return 0; }
int libusb_claim_interface (libusb_device_handle *h, int interface) { (void) h; (void) interface; return 0; }
int libusb_release_interface (libusb_device_handle *h, int interface) { (void) h; (void) interface; return 0; }
int libusb_clear_halt (libusb_device_handle *h, unsigned char endpoint) { (void) h; (void) endpoint; return 0; }

int
libusb_control_transfer (libusb_device_handle *h, uint8_t type, uint8_t request, uint16_t value, uint16_t index,
			 unsigned char *data, uint16_t length, unsigned int timeout)
{
	(void) h; (void) type; (void) request; (void) value; (void) index; (void) data; (void) length; (void) timeout;
	return 0;
}

int
libusb_hotplug_register_callback (libusb_context *ctx, int events, int flags, int vendor, int product, int class,
				  libusb_hotplug_callback_fn callback, void *data,
				  libusb_hotplug_callback_handle *handle)
{
	(void) ctx; (void) events; (void) flags; (void) vendor; (void) product; (void) class; (void) callback; (void) data;
	if (handle != NULL)
		*handle = 1;
	return 0;
}

void
libusb_hotplug_deregister_callback (libusb_context *ctx, libusb_hotplug_callback_handle handle)
{
	(void) ctx; (void) handle;
}

/* ---- Control channel: reads and writes of the registers ---- */

int
libusb_bulk_transfer (libusb_device_handle *h, unsigned char endpoint, unsigned char *data, int length,
		      int *transferred, unsigned int timeout)
{
	static uint8_t command[70000];
	const uint32_t magic = 0x43563355;
	uint16_t code, id, size, acknowledge;
	uint64_t address;

	(void) h; (void) timeout;
	if (endpoint == CONTROL_OUT && (size_t) length <= sizeof command) {
		memcpy (command, data, length);
		if (transferred != NULL)
			*transferred = length;
		return 0;
	}
	if (endpoint != CONTROL_IN)
		return LIBUSB_ERROR_TIMEOUT;

	/* Header: magic, status or flags, code, size, id. Then the address, and the data or its size. */
	memcpy (&code, command + 6, 2);
	memcpy (&size, command + 8, 2);
	memcpy (&id, command + 10, 2);
	memcpy (&address, command + 12, 8);
	acknowledge = code + 1;
	memset (data, 0, 16);
	memcpy (data, &magic, 4);
	memcpy (data + 6, &acknowledge, 2);
	memcpy (data + 10, &id, 2);
	if (code == 0x0800) {
		memcpy (&size, command + 22, 2);
		if (address + size > sizeof registers || size + 12 > length)
			return LIBUSB_ERROR_IO;
		memcpy (data + 12, registers + address, size);
	} else {
		size -= 8;
		if (address + size > sizeof registers)
			return LIBUSB_ERROR_IO;
		memcpy (registers + address, command + 20, size);
		size = 4;
	}
	memcpy (data + 8, &size, 2);
	*transferred = 12 + size;
	return 0;
}

/* ---- Data channel ---- */

struct node {
	struct node *next;
	int pending;             /* submitted, and its callback has not started */
	int cancelled;
	unsigned char *buffer;   /* as submitted */
	int length;
	struct libusb_transfer transfer;
};

#define NODE(t) ((struct node *) ((char *) (t) - offsetof (struct node, transfer)))

static struct node *head, *tail;
static pthread_mutex_t queue_lock = PTHREAD_MUTEX_INITIALIZER;

struct libusb_transfer *
libusb_alloc_transfer (int iso_packets)
{
	(void) iso_packets;
	return &((struct node *) calloc (1, sizeof (struct node)))->transfer;
}

/* The memory of a transfer freed too early is kept, for the error to be the only effect. */
void
libusb_free_transfer (struct libusb_transfer *transfer)
{
	if (transfer == NULL)
		return;
	if (__atomic_load_n (&NODE (transfer)->pending, __ATOMIC_SEQ_CST)) {
		host_error ("a transfer is freed before its callback");
		return;
	}
	free (NODE (transfer));
}

int
libusb_submit_transfer (struct libusb_transfer *transfer)
{
	struct node *node = NODE (transfer);

	pthread_mutex_lock (&queue_lock);
	node->next = NULL;
	node->cancelled = 0;
	node->buffer = transfer->buffer;
	node->length = transfer->length;
	__atomic_store_n (&node->pending, 1, __ATOMIC_SEQ_CST);
	if (tail != NULL)
		tail->next = node;
	else
		head = node;
	tail = node;
	pthread_mutex_unlock (&queue_lock);
	return 0;
}

int
libusb_cancel_transfer (struct libusb_transfer *transfer)
{
	struct node *node;

	pthread_mutex_lock (&queue_lock);
	for (node = head; node != NULL && node != NODE (transfer); node = node->next);
	if (node != NULL)
		node->cancelled = 1;
	pthread_mutex_unlock (&queue_lock);
	return node != NULL ? 0 : LIBUSB_ERROR_NOT_FOUND;
}

static void
complete (struct node *node)
{
	if (node->transfer.buffer != node->buffer || node->transfer.length != node->length)
		host_error ("a transfer is changed before its callback");
	__atomic_store_n (&node->pending, 0, __ATOMIC_SEQ_CST);
	node->transfer.callback (&node->transfer);
}

/* A cancelled transfer first, else the oldest one when the camera sends. */
static struct node *
next_transfer (void)
{
	struct node *node, *previous = NULL;

	pthread_mutex_lock (&queue_lock);
	for (node = head; node != NULL && !node->cancelled; node = node->next)
		previous = node;
	if (node == NULL && get32 (ACQUISITION) && get32 (SIRM_CONTROL)) {
		node = head;
		previous = NULL;
	}
	if (node != NULL) {
		if (previous != NULL)
			previous->next = node->next;
		else
			head = node->next;
		if (tail == node)
			tail = previous;
	}
	pthread_mutex_unlock (&queue_lock);
	return node;
}

static size_t
make_leader (uint8_t *packet, uint64_t frame)
{
	const uint32_t magic = 0x4c563355, mono8 = 0x01080001, width = 1024, height = payload / width;
	const uint16_t size = LEADER_SIZE, image = 1;

	memcpy (packet, &magic, 4);
	memcpy (packet + 6, &size, 2);
	memcpy (packet + 8, &frame, 8);
	memcpy (packet + 18, &image, 2);
	memcpy (packet + 28, &mono8, 4);
	memcpy (packet + 32, &width, 4);
	memcpy (packet + 36, &height, 4);
	return LEADER_SIZE;
}

static size_t
make_trailer (uint8_t *packet, uint64_t frame)
{
	const uint32_t magic = 0x54563355;
	const uint16_t size = TRAILER_SIZE;

	memcpy (packet, &magic, 4);
	memcpy (packet + 6, &size, 2);
	memcpy (packet + 8, &frame, 8);
	memcpy (packet + 20, &payload, 8);
	return TRAILER_SIZE;
}

/* Sends the next packet of the frame to the next transfer. Returns 0 when there is nothing to do. */
static int
send_packet (void)
{
	static enum { LEADER, PAYLOAD, TRAILER } next = LEADER;
	static uint64_t frame, sent;
	static struct node *late;
	static uint8_t image[1 << 20];
	uint8_t packet[64] = { 0 };
	const void *data = packet;
	struct node *node = next_transfer ();
	struct libusb_transfer *transfer;
	struct iovec from, to;
	size_t size;
	int is_last_payload = 0, is_trailer = 0;

	if (node == NULL)
		return 0;
	transfer = &node->transfer;
	transfer->actual_length = 0;
	if (node->cancelled) {
		transfer->status = LIBUSB_TRANSFER_CANCELLED;
		complete (node);
		if (late != NULL)
			complete (late);
		late = NULL;
		return 1;
	}

	switch (next) {
	case LEADER:
		size = make_leader (packet, ++frame);
		sent = 0;
		next = PAYLOAD;
		break;
	case PAYLOAD:
		size = payload - sent < get32 (SIRM_PAYLOAD_SIZE) ? payload - sent : get32 (SIRM_PAYLOAD_SIZE);
		memset (image, 1 + frame % 100, size);
		data = image;
		sent += size;
		is_last_payload = sent >= payload;
		if (is_last_payload)
			next = TRAILER;
		/* The transfers of a leader and a trailer are small. They get a payload after a frame that did not fit. */
		if (transfer->length > 64 &&
		    !is_in_live_block (transfer->buffer, size < (size_t) transfer->length ? size : (size_t) transfer->length))
			host_error ("a payload is written outside the live memory of the host");
		break;
	default:
		usleep (2000);   /* the frame rate */
		size = make_trailer (packet, frame);
		is_trailer = 1;
		next = LEADER;
	}

	transfer->status = LIBUSB_TRANSFER_COMPLETED;
	if (size > (size_t) transfer->length) {
		size = transfer->length;
		transfer->status = LIBUSB_TRANSFER_OVERFLOW;
	}
	from = (struct iovec) { (void *) data, size };
	to = (struct iovec) { transfer->buffer, size };
	if (process_vm_writev (getpid (), &from, 1, &to, 1, 0) == (ssize_t) size)
		transfer->actual_length = size;
	else
		transfer->status = LIBUSB_TRANSFER_ERROR;

	if (late_payload && is_last_payload && late == NULL) {
		late = node;
		return 1;
	}
	complete (node);
	if (is_trailer && late != NULL) {
		usleep (5000);
		__atomic_add_fetch (&n_late_callbacks, 1, __ATOMIC_SEQ_CST);
		complete (late);
		late = NULL;
	}
	return 1;
}

int
libusb_handle_events_timeout (libusb_context *ctx, struct timeval *timeout)
{
	(void) ctx; (void) timeout;
	if (!send_packet ())
		usleep (500);
	return 0;
}
