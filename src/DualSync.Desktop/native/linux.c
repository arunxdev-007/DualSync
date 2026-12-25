#include <pulse/pulseaudio.h>
#include <json-c/json.h>
#include <unistd.h>
#include <stdlib.h>
#include <string.h>
#include <stdint.h>
#include <stdio.h>

// All callbacks run on one Pulse mainloop. No server modules, default changes or persistent routes.
static pa_mainloop *loop;
static pa_context *server;
static pa_stream *input, **outputs;
static int target_count, found, running, stopping;
static char **targets, *primary, *monitor;
static json_object *devices;
static const pa_sample_spec format = { PA_SAMPLE_FLOAT32LE, 48000, 2 };

static void stop(const char *error) {
    if (stopping) return;
    stopping = 1;
    if (error) fprintf(stderr, "%s\n", error);
    pa_mainloop_quit(loop, error ? 1 : 0);
}

static void watch(pa_operation *op) {
    if (op) pa_operation_unref(op);
    else stop("The audio server rejected the request.");
}

static void stream_state(pa_stream *s, void *data) {
    (void)data;
    if (!PA_STREAM_IS_GOOD(pa_stream_get_state(s))) {
        stop("An audio stream disconnected. Refresh your devices.");
        return;
    }
    if (running || !input || pa_stream_get_state(input) != PA_STREAM_READY) return;
    for (int i = 0; i < target_count; ++i)
        if (!outputs[i] || pa_stream_get_state(outputs[i]) != PA_STREAM_READY) return;
    running = 1;
    puts("READY");
    fflush(stdout);
}

static void samples(pa_stream *s, size_t available, void *data) {
    (void)available;
    (void)data;
    const void *block;
    size_t bytes;
    if (pa_stream_peek(s, &block, &bytes) != 0) {
        stop("Cannot read the playback monitor.");
        return;
    }
    if (!bytes) return;
    if (block && running) {
        for (int i = 0; i < target_count; ++i) {
            // Each destination has its own bounded buffer. Never wait for a slow device.
            size_t space = pa_stream_writable_size(outputs[i]);
            if (space == (size_t)-1 || (space >= bytes &&
                pa_stream_write(outputs[i], block, bytes, NULL, 0, PA_SEEK_RELATIVE) < 0)) {
                stop("An output stopped accepting audio.");
                break;
            }
        }
    }
    if (pa_stream_drop(s) < 0) stop("Playback monitor stopped.");
}

static pa_stream *open_stream(const char *device, int capture) {
    pa_stream *s = pa_stream_new(server, capture ? "System monitor" : "DualSync output", &format, NULL);
    if (!s) return NULL;
    pa_stream_set_state_callback(s, stream_state, NULL);
    // Float stereo, 10 ms fragments, 60 ms playback target, 250 ms maximum.
    pa_buffer_attr attr = { 96000, 23040, UINT32_MAX, 3840, 3840 };
    pa_stream_flags_t flags = PA_STREAM_DONT_MOVE | PA_STREAM_ADJUST_LATENCY;
    if (capture) pa_stream_set_read_callback(s, samples, NULL);
    int result = capture ? pa_stream_connect_record(s, device, &attr, flags) :
        pa_stream_connect_playback(s, device, &attr, flags, NULL, NULL);
    if (result < 0) {
        pa_stream_unref(s);
        return NULL;
    }
    return s;
}

static void sink_info(pa_context *c, const pa_sink_info *s, int end, void *data) {
    (void)c;
    (void)data;
    if (end < 0) { stop("Cannot enumerate audio outputs."); return; }
    if (!end) {
        if (!s || !s->name || (s->active_port && s->active_port->available == PA_PORT_AVAILABLE_NO)) return;
        int current = !strcmp(s->name, primary);
        json_object *item = json_object_new_object();
        json_object_object_add(item, "Id", json_object_new_string(s->name));
        json_object_object_add(item, "Name", json_object_new_string(s->description ? s->description : s->name));
        json_object_object_add(item, "IsDefault", json_object_new_boolean(current));
        json_object_array_add(devices, item);
        if (current && s->monitor_source_name) monitor = strdup(s->monitor_source_name);
        for (int i = 0; i < target_count; ++i)
            if (!strcmp(s->name, targets[i])) ++found;
        return;
    }
    if (!target_count) {
        puts(json_object_to_json_string(devices));
        stop(NULL);
        return;
    }
    if (!monitor || found != target_count) { stop("An endpoint is unavailable. Refresh devices."); return; }
    for (int i = 0; i < target_count; ++i) {
        outputs[i] = open_stream(targets[i], 0);
        if (!outputs[i]) { stop("Cannot open an extra output."); return; }
    }
    input = open_stream(monitor, 1);
    if (!input) stop("Cannot open the system output monitor.");
}

static void server_info(pa_context *c, const pa_server_info *info, void *data) {
    (void)data;
    if (!info || !info->default_sink_name || (primary && strcmp(primary, info->default_sink_name))) {
        stop("Default output changed. Check your devices and restart.");
        return;
    }
    if (primary) return;
    primary = strdup(info->default_sink_name);
    if (!primary) { stop("Cannot read the default output."); return; }
    watch(pa_context_get_sink_info_list(c, sink_info, NULL));
}

static void changed(pa_context *c, pa_subscription_event_type_t type, uint32_t index, void *data) {
    (void)type;
    (void)index;
    (void)data;
    watch(pa_context_get_server_info(c, server_info, NULL));
}

static void connected(pa_context *c, void *data) {
    if (pa_context_get_state(c) == PA_CONTEXT_READY) {
        if (target_count) {
            primary = strdup(data);
            if (!primary) { stop("Cannot read system device."); return; }
            pa_context_set_subscribe_callback(c, changed, NULL);
            watch(pa_context_subscribe(c, PA_SUBSCRIPTION_MASK_SERVER, NULL, NULL));
            watch(pa_context_get_server_info(c, server_info, NULL));
            watch(pa_context_get_sink_info_list(c, sink_info, NULL));
        } else watch(pa_context_get_server_info(c, server_info, NULL));
    } else if (!PA_CONTEXT_IS_GOOD(pa_context_get_state(c))) {
        stop("Connect to a running PulseAudio or PipeWire Pulse server.");
    }
}

static void close_pipe(pa_mainloop_api *api, pa_io_event *event, int fd, pa_io_event_flags_t flags, void *data) {
    (void)api; (void)event; (void)fd; (void)flags; (void)data;
    stop(NULL);
}

int main(int argc, char **argv) {
    if (argc >= 4 && !strcmp(argv[1], "route")) {
        target_count = argc - 3;
        targets = argv + 3;
        for (int i = 3; i < argc; ++i)
            for (int j = 2; j < i; ++j) if (!strcmp(argv[i], argv[j])) return 2;
    } else if (argc != 2 || strcmp(argv[1], "list")) return 2;

    devices = json_object_new_array();
    outputs = calloc((size_t)target_count, sizeof(*outputs));
    loop = pa_mainloop_new();
    if (!loop || !devices || (target_count && !outputs)) return 1;
    pa_mainloop_api *api = pa_mainloop_get_api(loop);
    if (target_count && !api->io_new(api, STDIN_FILENO, PA_IO_EVENT_INPUT | PA_IO_EVENT_HANGUP,
                                     close_pipe, NULL)) return 1;
    server = pa_context_new(api, "DualSync");
    if (!server) return 1;
    pa_context_set_state_callback(server, connected, target_count ? argv[2] : NULL);
    int result = 1;
    if (pa_context_connect(server, NULL, PA_CONTEXT_NOAUTOSPAWN, NULL) == 0)
        pa_mainloop_run(loop, &result);
    if (input) pa_stream_unref(input);
    for (int i = 0; i < target_count; ++i) if (outputs[i]) pa_stream_unref(outputs[i]);
    pa_context_disconnect(server);
    pa_context_unref(server);
    pa_mainloop_free(loop);
    json_object_put(devices);
    free(outputs);
    free(monitor);
    free(primary);
    return result;
}
