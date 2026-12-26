/* Checks the asynchronous USB3 stream of Aravis on the emulated camera of u3v-emulator.c (#39).
 *
 * usage: stream-check <case>, with the emulator in LD_PRELOAD. Exits with 0 when the case passes.
 *   same      popped buffers are pushed back
 *   replace   each popped buffer is freed, and a new one is pushed
 *   smaller   the same, with new buffers four times too small
 *   resize    the same, with new buffers four times too small on the same data
 *   empty     the first buffer has a size of 0
 *   emptied   each popped buffer is freed, and an empty one is pushed
 *   repush    popped buffers are pushed back at once, while the stream is still in its callback
 */
#define _GNU_SOURCE   /* RTLD_DEFAULT */
#include <arv.h>
#include <dlfcn.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define N_FRAMES 60
#define UNWRITTEN 0xEE

static gboolean slow_callback;

static void
stream_cb (void *data, ArvStreamCallbackType type, ArvBuffer *buffer)
{
	(void) data; (void) buffer;
	if (slow_callback && type == ARV_STREAM_CALLBACK_TYPE_BUFFER_DONE)
		g_usleep (1000);
}

static ArvBuffer *
new_buffer (size_t size)
{
	ArvBuffer *buffer = arv_buffer_new_allocate (size);
	size_t received;

	memset ((void *) arv_buffer_get_data (buffer, &received), UNWRITTEN, size);
	return buffer;
}

/* TRUE when nothing was written in the data after the first @size bytes. */
static gboolean
is_unwritten_after (const unsigned char *data, size_t size, size_t payload)
{
	size_t i;

	for (i = size; i < payload; i++)
		if (data[i] != UNWRITTEN)
			return FALSE;
	return TRUE;
}

/* The emulated camera fills an image with one value between 1 and 100. */
static gboolean
has_image (ArvBuffer *buffer, size_t payload)
{
	size_t received, i;
	const unsigned char *data = arv_buffer_get_data (buffer, &received);

	if (received != payload)
		return FALSE;
	for (i = 0; i < payload; i++)
		if (data[i] != data[0] || data[i] == UNWRITTEN)
			return FALSE;
	return TRUE;
}

int
main (int argc, char **argv)
{
	int (*emulator_errors) (void) = (int (*) (void)) dlsym (RTLD_DEFAULT, "u3v_emulator_errors");
	int (*late_callbacks) (void) = (int (*) (void)) dlsym (RTLD_DEFAULT, "u3v_emulator_late_callbacks");
	const char *name = argc == 2 ? argv[1] : "";
	gboolean replace = !strcmp (name, "replace"), smaller = !strcmp (name, "smaller"), empty = !strcmp (name, "empty"),
		resize = !strcmp (name, "resize"), emptied = !strcmp (name, "emptied");
	int n_good = 0, n_popped = 0, n_outside = 0, i;
	GError *error = NULL;
	ArvCamera *camera;
	ArvStream *stream;
	gboolean passed, frames_can_fail;
	size_t payload;

	slow_callback = !strcmp (name, "repush");
	if (!(replace || smaller || resize || empty || emptied || slow_callback || !strcmp (name, "same")) || emulator_errors == NULL || late_callbacks == NULL) {
		fprintf (stderr, "usage: LD_PRELOAD=u3v-emulator.so stream-check same|replace|smaller|resize|empty|emptied|repush\n");
		return 2;
	}

	camera = arv_camera_new ("Emu-EMU0001-1", &error);
	if (camera == NULL) {
		fprintf (stderr, "cannot open the emulated camera: %s\n", error->message);
		return 2;
	}
	payload = arv_camera_get_payload (camera, NULL);
	stream = arv_camera_create_stream (camera, stream_cb, NULL, &error);
	if (stream == NULL) {
		fprintf (stderr, "cannot create the stream: %s\n", error->message);
		return 2;
	}
	if (empty)
		arv_stream_push_buffer (stream, arv_buffer_new_allocate (0));
	for (i = 0; i < (slow_callback ? 2 : 4); i++)
		arv_stream_push_buffer (stream, resize ?
			arv_buffer_new (payload, memset (g_malloc (payload), UNWRITTEN, payload)) : new_buffer (payload));
	arv_camera_start_acquisition (camera, NULL);

	for (i = 0; i < N_FRAMES; i++) {
		ArvBuffer *buffer = arv_stream_timeout_pop_buffer (stream, 1000000);

		if (buffer == NULL)
			break;
		n_popped++;
		if (arv_buffer_get_status (buffer) == ARV_BUFFER_STATUS_SUCCESS && (slow_callback || has_image (buffer, payload)))
			n_good++;
		if (resize) {
			size_t size;
			unsigned char *data = (unsigned char *) arv_buffer_get_data (buffer, &size);

			/* The first buffers have the size of the payload, those that replace them a quarter of it. */
			if (i >= 4 && !is_unwritten_after (data, payload / 4, payload))
				n_outside++;
			g_object_unref (buffer);
			memset (data, UNWRITTEN, payload);
			buffer = arv_buffer_new (payload / 4, data);
		} else if (emptied) {
			g_object_unref (buffer);
			buffer = arv_buffer_new_allocate (0);
		} else if (replace || smaller) {
			g_object_unref (buffer);
			buffer = new_buffer (smaller ? payload / 4 : payload);
		}
		arv_stream_push_buffer (stream, buffer);
	}

	arv_camera_stop_acquisition (camera, NULL);
	g_object_unref (stream);
	g_object_unref (camera);

	/* Without this, a late mode that does nothing would pass. */
	if (g_getenv ("U3V_LATE_PAYLOAD") != NULL && late_callbacks () < N_FRAMES / 4) {
		fprintf (stderr, "only %d callbacks came late\n", late_callbacks ());
		return 2;
	}

	/* A buffer of a wrong size shifts the transfers of the frames that follow, and a frame whose trailer comes before
	 * its last payload is incomplete for Aravis: only the memory and the return of the buffers are checked then. */
	frames_can_fail = smaller || resize || empty || emptied || g_getenv ("U3V_LATE_PAYLOAD") != NULL;
	passed = n_popped == N_FRAMES && emulator_errors () == 0 && n_outside == 0 && (frames_can_fail || n_good == N_FRAMES);
	printf ("%-8s %s: %d popped of %d, %d good, %d written outside, %d emulator errors\n", name, passed ? "passed" : "FAILED",
		n_popped, N_FRAMES, n_good, n_outside, emulator_errors ());
	return passed ? 0 : 1;
}
