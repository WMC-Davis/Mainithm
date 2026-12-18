/* Keep the game-owned carousel timeline and one real matching box.
   Slot 7 is MATE's empty sentinel. The new card fills ONLY that space. */
#define AT(va) (baseExe+((va)-0x400000))
enum { MODE=32,POS,FRAME,STATUS,SEQ,WIDTH,HEIGHT,PAINT,SONG_ID,DRAW_ID,DRAW_TIME,
       SLIDE_FROM,SLIDE_TO,SLIDE_AT,NATIVE_BAR };
enum { OFFER=1,RECRUIT,CAN_START,CAN_JOIN,LOCKED,UNAVAILABLE,STARTING,
       INVITED,FOUND,NO_ROOM,NOT_FOUND,BROWSE,INVITE_HEADER, LEAVE_LINK=15 };
static int nativeSupported(void){
    return WORD_AT(AT(0xba6c80),0)==0x6aec8b55 && WORD_AT(AT(0xccf8f0),0)==0xa154ec83 &&
           WORD_AT(AT(0xa9c8c0),0)==0x5624ec83 && WORD_AT(AT(0xcb8b90),0)==0xe908498b &&
           WORD_AT(AT(0xe576a0),0)==0x8df18b56 && WORD_AT(AT(0xe576ab),0)==0x5078468b &&
           WORD_AT(AT(0xe576b1),0)==0x00a892ff && WORD_AT(AT(0xe576d3),0)==0x3d4451ff;
}
void compose(void*,volatile u32*,u32);
void dropSurface(void);
typedef void (THIS *Drain)(void*);
static Drain drain;
static void THIS finalFrame(u8 *queue){
    compose(PTR_AT(queue,0x78-0x34),bus,GetTickCount());
    drain(queue);
}
#ifndef TEST_HOST
typedef void (THIS *Render)(void*,int);
typedef void (THIS *Pair)(void*,u32,u32);
typedef void (*Sound)(u32*,u32*,u32*,int,int);
static void menus(u8 *m){ ((Render)AT(0xccf8f0))(m,0); }
static void oneSong(u8 *m){ ((Pair)AT(0xcb8b90))(PTR_AT(m,0x68),0,1); }
static void cue(u32 id){
    u32 handle[4]={0},zero=0;
    ((Sound)AT(0xa9c8c0))(handle,&id,&zero,0,1);
}
#else
static u32 trace[32];
EXPORT u32 drawing(u32 i){return i<32?trace[i]:0;}
static void menus(u8 *m){ for(int i=0;i<9;i++) trace[9+i]=WORD_AT(m,0xd0+i*4); }
static void oneSong(u8 *m){(void)m;trace[18]++;}
static void cue(u32 id){trace[24]=id;}
#endif
/* Virtual steps play only the two stock selection motions. The game
   still owns its song choice and its normal menu index throughout. */
void motionStart(u32 tick);
static void slide(u8 *m,int key,int virtualStep,u32 t) {
    u32 pos=bus[POS];
    if(pos<1 || pos>5) return;
    bus[SLIDE_AT]=0;
    bus[SLIDE_FROM]=pos; bus[SLIDE_TO]=key==LEFT ? pos+1:pos-1;
    motionStart(t);
    bus[SLIDE_AT]=t;
    if(!virtualStep) return;
#ifndef TEST_HOST
    typedef void (THIS *Play)(void*,u32,u32,float,float);
    u8 *ui=PTR_AT(PTR_AT(m,0x68),8)+0x10;
    m[0x124]=0;
    ((Play)AT(0xba6c80))(ui,0x10f0000,key==LEFT?0x10f3c00:0x10f4000,0.f,1.f);
#else
    (void)m; trace[25]++;
#endif
}
static void surface(u32 mode,u32 pos,u32 song){
    if(!mode || (mode>=INVITED && mode!=LEAVE_LINK) || mode==CAN_JOIN || mode==LOCKED) bus[SLIDE_AT]=0;
    bus[SONG_ID]=song;bus[POS]=pos;bus[MODE]=mode;
}
static u8 *lastObj;
static u32 lastMode,lastIndex,lastState,lastRoom,lastId;
static int dirty(u8 *m,u32 mode,u32 index,u32 state,u32 id){
    u32 room=bus[ROOM];
    if(lastObj==m && lastMode==mode && lastIndex==index &&
       lastRoom==room && lastState==state && lastId==id) return 0;
    lastObj=m;lastMode=mode;lastIndex=index;lastState=state;lastRoom=room;lastId=id;
    return 1;
}
/* Use the same arrow visibility and button enable APIs as the submenu.
   Stock menus() rebuilds all permissions on leaving the virtual card. */
static void hostActions(u8 *m,u32 state){
    int browse=state==OFFER || state==UNAVAILABLE || state==LEAVE_LINK;
#ifndef TEST_HOST
    typedef void (THIS *Toggle)(void *,int *,int);
    u8 *view=PTR_AT(m,0x68);
    if(!view || !PTR_AT(view,8) || !PTR_AT(PTR_AT(view,8),8) ||
       WORD_AT(AT(0xcb55e0),0)!=0xe908498b || WORD_AT(AT(0xcb67e0),0)!=0x8b08498b) return;
    int both=2;
    ((Toggle)AT(0xcb55e0))(view,&both,browse);
    const int actions[]={LEFT,RIGHT,10,11,56,15,36,4,5,77};
    for(u32 i=0;i<sizeof(actions)/sizeof(actions[0]);i++){
        int action=actions[i];
        int active=i<2?browse:i>=7 && state!=UNAVAILABLE && state!=STARTING;
        ((Toggle)AT(0xcb67e0))(view,&action,active);
    }
#else
    (void)m;trace[26]=browse;
#endif
}
static void menuBar(u8 *m,u32 state,int focus,u32 id){
    u32 *slots=(u32*)(m+0xd0),old[9],save=WORD_AT(m,0x11c);
    int pos=-1;
    if(!state){surface(0,0,0);menus(m);return;}
    if(state==CAN_JOIN || state==LOCKED){
        surface(state,4,id);return;
    }
    for(int i=0;i<9;i++){
        old[i]=slots[i];
        if(old[i]>7){surface(0,0,0);return;}
        if(!old[i]) pos=i;
    }
    if(focus){
        if(slots[4]==1){
            for(int i=8;i>4;i--) slots[i]=old[i-1];
        } else if(slots[4]==0){
            for(int i=0;i<4;i++) slots[i]=old[i+1];
        } else return;
        pos=4;
    } else if(pos>=1 && pos<4){
        for(int i=0;i<pos;i++) slots[i]=old[i+1];
    } else if(pos==4){
        for(int i=8;i>5;i--) slots[i]=old[i-1];
        pos=5;
    } else {surface(0,0,0);return;}
    slots[pos]=7;
    menus(m);
    for(int i=0;i<9;i++) slots[i]=old[i];
    WORD_AT(m,0x11c)=save;
    if(focus) hostActions(m,state);
    surface(state,(u32)pos,id);
}

