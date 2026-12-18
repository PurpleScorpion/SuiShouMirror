// Simulate the SDL event loop and capture UHID reports without a device.
#include <stdio.h>
#include "uhid/mouse_uhid.h"
#include <windows.h>
#include <SDL3/SDL.h>
static int count;
static struct sc_hid_input last;
static void sc_mouse_uhid_send_input(struct sc_mouse_uhid *m,const struct sc_hid_input *h,const char *name){
    last=*h;count++;
}
static Uint64 test_clock=200;
static Uint32 next_event;
static bool wait_fake(SDL_Event *e){ e->type=next_event;return true; }
static bool wait_timeout(SDL_Event *e,int ms){ test_clock+=ms;return false; }
#define SDL_GetTicks() test_clock
#define SDL_WaitEvent(e) wait_fake(e)
#define SDL_WaitEventTimeout(e,ms) wait_timeout(e,ms)
#include "local-touch.h"
#define CHECK(cond) do { if(!(cond)){printf("FAIL at line %d\n",__LINE__);return 1;} } while(0)
int main(void){
    struct sc_mouse_uhid device={0};
    touch_device=&device;local_touch=true;
    struct sc_position p={.screen_size={656,1440},.point={328,720}};
    struct sc_mouse_click_event c={.position=p,.button=SC_MOUSE_BUTTON_LEFT,.action=SC_ACTION_DOWN};
    struct sc_mouse_motion_event m={.position=p,.buttons_state=SC_MOUSE_BUTTON_LEFT};
    for(int i=0;i<10000;i++){m.position.point.x=i%656;local_motion(&device,&m);}
    CHECK(!count);
    c.position.point.x=-1;local_click(&device,&c);CHECK(!count);
    c.position=p;local_click(&device,&c);
    CHECK(count==1&&last.size==7&&last.data[0]==1&&last.data[6]==1&&prev_x>16383&&prev_x<16420&&prev_y>16383&&prev_y<16420);
    for(int i=0;i<1000;i++){m.position.point.x=i%656;local_motion(&device,&m);test_clock++;}
    CHECK(count==251);
    c.action=SC_ACTION_UP;c.position.point.x=655;c.position.point.y=0;local_click(&device,&c);
    CHECK(!pressed && prev_x==32767 && prev_y==0 && last.data[0]==0);
    c.action=SC_ACTION_DOWN;local_click(&device,&c);CHECK(pressed);
    SDL_Event event;
    next_event=SDL_EVENT_WINDOW_HIDDEN;
    ssm_wait_event(&event);CHECK(!pressed&&last.data[0]==0);
    struct sc_mouse_scroll_event wheel={.position=p,.vscroll=-1};
    local_scroll(&device,&wheel);int first=prev_y;
    CHECK(pressed&&wheel_step==1);ssm_wait_event(&event);CHECK(!wheel_step&&!pressed&&first-prev_y==4400);
    local_scroll(&device,&wheel);release_touch();CHECK(!pressed&&!wheel_step);
    CHECK(SDL_Init(SDL_INIT_VIDEO));
    SDL_Window *window=SDL_CreateWindow("SDL wheel test",320,600,SDL_WINDOW_HIDDEN);
    CHECK(window);
    HWND test_hwnd=SDL_GetPointerProperty(SDL_GetWindowProperties(window),SDL_PROP_WINDOW_WIN32_HWND_POINTER,NULL);
    event.wheel.windowID=SDL_GetWindowID(window);
    CHECK(test_hwnd&&SetPropW(test_hwnd,L"SuiShouMirror.LongSwipe",(HANDLE)1));
    next_event=SDL_EVENT_MOUSE_WHEEL; ssm_wait_event(&event);
    wheel.position.point.x=650;wheel.position.point.y=1;
    local_scroll(&device,&wheel);first=prev_y;int reports=count;
    CHECK(pressed&&first==26214&&prev_x<=24576);
    local_scroll(&device,&wheel);CHECK(count==reports);
    int last_step=0;
    for(int i=0;i<12;i++){
        int from=prev_y;advance_wheel();last_step=from-prev_y;
        CHECK(pressed&&last_step>0&&prev_y>=6554);
    }
    CHECK(first-prev_y==19660&&last_step>1800);
    advance_wheel();CHECK(!pressed&&!wheel_step);
    wheel.vscroll=1;wheel.position.point.y=1439;
    local_scroll(&device,&wheel);first=prev_y;
    ssm_wait_event(&event);CHECK(!pressed&&prev_y-first==19660);
    local_scroll(&device,&wheel);wheel.vscroll=-1;local_scroll(&device,&wheel);
    CHECK(pressed&&wheel_step==1&&wheel_delta==-19660);
    release_touch();
    RemovePropW(test_hwnd,L"SuiShouMirror.LongSwipe");
    ssm_wait_event(&event);local_scroll(&device,&wheel);first=prev_y;
    ssm_wait_event(&event);CHECK(!pressed&&first-prev_y==4400);
    SDL_DestroyWindow(window);SDL_Quit();
    puts("PASS long swipe 60 percent, release velocity, edges, reverse, duplicate, standard restore");
    c.position.screen_size=(struct sc_size){1440,656};c.position.point.x=0;
    local_click(&device,&c);CHECK(prev_x==32767&&prev_y==0);release_touch();
    initial_rotation=3;local_click(&device,&c);CHECK(prev_x==0&&prev_y==32767);release_touch();
    puts("PASS 10000 hover events -> zero reports, margins, center, drag, up, hidden, scroll, rotation");
    return 0;
}
