// SuiShouMirror: use the local Windows cursor and an absolute HID digitizer.
// A report holds a tip switch and two little-endian 15-bit screen coordinates.
#include <stdlib.h>
#include <windows.h>
#include <SDL3/SDL.h>
#include "hid/hid_keyboard.h"
static bool local_touch, pressed;
static int initial_rotation;
static struct sc_mouse_uhid *touch_device;
static uint16_t prev_x, prev_y;
static Uint64 last_drag;
static const uint8_t touch_desc[]={
    0x05,0x0d, 0x09,0x04, 0xa1,0x01, // Digitizers / Touch Screen
    0x09,0x22, 0xa1,0x02,            // Finger
    0x09,0x42, 0x15,0, 0x25,1, 0x75,1, 0x95,1, 0x81,2,
    0x75,7, 0x81,3,                 // pad to byte
    0x09,0x51, 0x25,0x7f, 0x75,8, 0x81,2, // contact id
    0x05,1, 0x09,0x30, 0x09,0x31,   // X, Y
    0x15,0, 0x26,0xff,0x7f, 0x75,16, 0x95,2, 0x81,2,
    0xc0, 0x05,0x0d, 0x09,0x54, 0x25,0x01, 0x75,8, 0x95,1, 0x81,2, // contact count
    0xc0
};
static void local_report(struct sc_mouse_uhid *mouse,bool down,uint16_t x,uint16_t y){
    if(down==pressed&&x==prev_x&&y==prev_y)return;
    struct sc_hid_input hid={.hid_id=SC_HID_ID_MOUSE,.size=7,
        .data={down,0,x & 255,x >> 8,y & 255,y >> 8,1}};
    sc_mouse_uhid_send_input(mouse,&hid,"local touch");
    prev_x=x;prev_y=y;pressed=down;
}
static uint16_t local_axis(int p,int size){
    if(p<=0)return 0;
    if(p>=size-1)return 32767;
    return (uint16_t)(((uint32_t)p*32768+16384)/size);
}
static int orientation(struct sc_position p){
    // Xiaomi phones are portrait in their natural orientation.
    if(p.screen_size.width>p.screen_size.height)return initial_rotation==3?3:1;
    return initial_rotation==2?2:0;
}
static void rotated_report(struct sc_mouse_uhid *mouse,bool down,int x,int y,int rotation){
    switch(rotation){
        case 1:local_report(mouse,down,32767-y,x);break;
        case 2:local_report(mouse,down,32767-x,32767-y);break;
        case 3:local_report(mouse,down,y,32767-x);break;
        default:local_report(mouse,down,x,y);
    }
}
static void local_move(struct sc_mouse_uhid *mouse,bool down,struct sc_position p){
    int w=p.screen_size.width,h=p.screen_size.height,x=p.point.x,y=p.point.y;
    if(!w||!h)return;
    if(!pressed&&(x<0||x>=w||y<0||y>=h))return;
    uint16_t ax=local_axis(x,w),ay=local_axis(y,h);
    rotated_report(mouse,down,ax,ay,orientation(p));
}

// Wheel gestures advance on the SDL main loop. Do not block the input thread.
static int wheel_step, wheel_start, wheel_x, wheel_delta, wheel_rotation;
static Uint64 wheel_due;
static bool long_swipe_requested, wheel_long;
// The launcher sets this property on this specific projection, including app changes.
static bool window_long_swipe(SDL_Event *event){
    SDL_Window *window=SDL_GetWindowFromEvent(event);
    if(!window)return false;
    HWND hwnd=SDL_GetPointerProperty(SDL_GetWindowProperties(window),SDL_PROP_WINDOW_WIN32_HWND_POINTER,NULL);
    return hwnd && GetPropW(hwnd,L"SuiShouMirror.LongSwipe")!=NULL;
}
static void release_touch(void){
    wheel_step=0;
    if(pressed)local_report(touch_device,false,prev_x,prev_y);
}
static void advance_wheel(void){
    if(wheel_step>=(wheel_long?13:11)){release_touch();return;}
    int k=wheel_step++;
    // Keep release speed on video feeds. The short reading gesture still eases out.
    int y=wheel_start+(wheel_long?wheel_delta*k*(k+24)/432:wheel_delta*k*(20-k)/100);
    rotated_report(touch_device,true,wheel_x,y,wheel_rotation);
    wheel_due=SDL_GetTicks()+(wheel_long&&k==12?6:12);
}
bool ssm_wait_event(SDL_Event *event){
    while(wheel_step){
        Sint64 left=(Sint64)wheel_due-(Sint64)SDL_GetTicks();
        if(left<=0){advance_wheel();continue;}
        if(SDL_WaitEventTimeout(event,(Sint32)left))goto got;
    }
    if(!SDL_WaitEvent(event))return false;
got:
    if(local_touch&&event->type==SDL_EVENT_MOUSE_WHEEL)
        long_swipe_requested=window_long_swipe(event);
    if(local_touch && (event->type==SDL_EVENT_WINDOW_FOCUS_LOST ||
            event->type==SDL_EVENT_WINDOW_HIDDEN || event->type==SDL_EVENT_WINDOW_MINIMIZED ||
            event->type==SDL_EVENT_QUIT))release_touch();
    return true;
}
static void local_motion(struct sc_mouse_uhid *mouse,const struct sc_mouse_motion_event *e){
    if(!pressed||wheel_step)return;
    bool down=(e->buttons_state & SC_MOUSE_BUTTON_LEFT)!=0;
    Uint64 now=SDL_GetTicks();
    if(down&&last_drag&&now-last_drag<4)return;
    last_drag=now;
    local_move(mouse,down,e->position);
}
static void local_click(struct sc_mouse_uhid *mouse,const struct sc_mouse_click_event *e){
    if(wheel_step)release_touch();
    bool down=e->action==SC_ACTION_DOWN;
    if(e->button==SC_MOUSE_BUTTON_RIGHT){
        if(!down || pressed)return;
        struct sc_hid_input esc={.hid_id=SC_HID_ID_KEYBOARD,.size=8,.data={0,0,0x29}};
        sc_mouse_uhid_send_input(mouse,&esc,"escape");
        esc.data[2]=0;
        sc_mouse_uhid_send_input(mouse,&esc,"release escape");
    }else if(e->button==SC_MOUSE_BUTTON_LEFT && down!=pressed){
        last_drag=0;
        if(!down)local_move(mouse,true,e->position);
        local_move(mouse,down,e->position);
    }
}
static void local_scroll(struct sc_mouse_uhid *mouse,const struct sc_mouse_scroll_event *e){
    if(!e->vscroll || (pressed&&!wheel_step))return;
    struct sc_position p=e->position;
    int w=p.screen_size.width,h=p.screen_size.height,x=p.point.x,y=p.point.y;
    if(x<0||x>=w||y<0||y>=h)return;
    if(wheel_step){
        if((wheel_delta>0)==(e->vscroll>0))return;
        release_touch();
    }
    wheel_long=long_swipe_requested;
    int distance=wheel_long?19660:4400;
    wheel_delta=e->vscroll>0?distance:-distance;
    wheel_x=local_axis(x,w);
    if(wheel_long){
        // Start and finish inside the middle 60% even when hovering near an edge.
        wheel_start=16384-wheel_delta/2;
        if(wheel_x<8192)wheel_x=8192;
        if(wheel_x>24576)wheel_x=24576;
    }else{
        wheel_start=local_axis(y,h)-wheel_delta/2;
        if(wheel_x<1800)wheel_x=1800;
        if(wheel_x>30960)wheel_x=30960;
        if(wheel_start<6900)wheel_start=6900;
        if(wheel_start>25800)wheel_start=25800;
    }
    wheel_rotation=orientation(p);
    wheel_step=1;
    rotated_report(mouse,true,wheel_x,wheel_start,wheel_rotation);
    wheel_due=SDL_GetTicks()+12;
}
