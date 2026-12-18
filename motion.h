// SuiShouMirror changes to scrcpy 5.1, controller thread, virtual mouse only.
// Bound the outgoing motion burst. Keep every other control message as a fence.
#include "hid/hid_mouse.h"
#include "util/tick.h"

static bool is_motion(const struct sc_control_msg *m) {
    return m->type == SC_CONTROL_MSG_TYPE_UHID_INPUT
            && m->uhid_input.id == SC_HID_ID_MOUSE && m->uhid_input.size == 5
            && (m->uhid_input.data[1] || m->uhid_input.data[2])
            && !m->uhid_input.data[3] && !m->uhid_input.data[4];
}

static bool merge_motion(struct sc_control_msg *a, const struct sc_control_msg *b) {
    if (!is_motion(a) || !is_motion(b) || a->uhid_input.data[0] != b->uhid_input.data[0])
        return false;
    int x = (int8_t)a->uhid_input.data[1], y = (int8_t)a->uhid_input.data[2];
    int dx = (int8_t)b->uhid_input.data[1], dy = (int8_t)b->uhid_input.data[2];
    if (x*dx < 0 || y*dy < 0 || abs(x+dx)>127 || abs(y+dy)>127) return false;
    a->uhid_input.data[1] = (uint8_t)(x+dx);
    a->uhid_input.data[2] = (uint8_t)(y+dy);
    return true;
}

#ifndef MOTION_TEST
// The caller holds the queue mutex. Waiting on the condition releases it.
static void pace_motion(struct sc_controller *ctl, struct sc_control_msg *m, sc_tick *last) {
    if (!is_motion(m)) { *last=0; return; }
    const sc_tick until=*last+SC_TICK_FROM_MS(4);
    while (!ctl->stopped && !ctl->resize_display.width) {
        if (sc_vecdeque_is_empty(&ctl->queue)) {
            if (!*last || sc_tick_now()>=until ||
                    !sc_cond_timedwait(&ctl->msg_cond,&ctl->mutex,until)) break;
        } else {
            const struct sc_control_msg *head=&ctl->queue.data[ctl->queue.origin];
            if (!merge_motion(m,head)) break;
            (void) sc_vecdeque_popref(&ctl->queue);
        }
    }
    *last=sc_tick_now();
}
#endif
