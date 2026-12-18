#define MOTION_TEST
#include "controller.h"
#include "motion.h"
#include <stdio.h>
#define REQUIRE(val) do { if (!(val)) { printf("FAILED line %d\n",__LINE__);return 1;} } while(0)
int main(void) {
    struct sc_control_msg b = {.type=SC_CONTROL_MSG_TYPE_UHID_INPUT,.uhid_input={.id=SC_HID_ID_MOUSE,.size=5,.data={0,1,255,0,0}}};
    struct sc_control_msg a=b;
    int x=0,y=0;
    for(int i=0;i<250;i++) {
        a=b;
        for(int j=0;j<3;j++) REQUIRE(merge_motion(&a,&b));
        x+=(int8_t)a.uhid_input.data[1];
        y+=(int8_t)a.uhid_input.data[2];
    }
    REQUIRE(x==1000 && y==-1000);
    a=b;a.uhid_input.data[0]=1; REQUIRE(!merge_motion(&a,&b));
    b.uhid_input.data[0]=1; REQUIRE(merge_motion(&a,&b)&&a.uhid_input.data[0]==1);
    a=b;a.uhid_input.data[3]=1;REQUIRE(!merge_motion(&a,&b));
    a=b;a.uhid_input.data[4]=1;REQUIRE(!merge_motion(&a,&b));
    a=b;a.uhid_input.data[1]=127;REQUIRE(!merge_motion(&a,&b));
    a=b;a.uhid_input.data[2]=1;REQUIRE(!merge_motion(&a,&b));
    a=b;a.uhid_input.data[1]=255;REQUIRE(!merge_motion(&a,&b));
    a=b;a.uhid_input.data[1]=a.uhid_input.data[2]=0;REQUIRE(!merge_motion(&a,&b));
    a=b;a.uhid_input.id=1;REQUIRE(!merge_motion(&a,&b));
    puts("PASS delta, drag, button, wheel, overflow, reversal, zero, non-mouse");return 0;
}
