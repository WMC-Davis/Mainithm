/* MATE 2.50 selection input. Work on the active local song list, not
   serialized Party data. Offsets below are for the verified x86 build only. */
enum { MANUAL_ROOM=1320100, DETAIL_FLAGS, PHONE_MASTER };
enum { OBSERVED=20,CARD,ROOM,OWNER,CHUID,GO,FORROOM,VIEW,VIEWTICK,FOCUS,KIND,UIBEAT };
enum { CANCEL=-1,JOIN=-2,START=-3,UNREADY=-4,LEFT=2,RIGHT=3,DECIDE=5,GENRE=12 };
enum { MATCH=1,SONG=2,EMPTY=3,MISSING=4,HOST_HINT=5,HOST_CARD=6,
       READY_HINT=7,WAITING=8,WRONG=9,EXIT_CARD=10 };
#define WORD_AT(p,k) (*(u32*)((u8*)(p)+(k)))
#define PTR_AT(p,k) (*(u8**)((u8*)(p)+(k)))
typedef void (THIS *Deploy)(void*,u32,u32,u32);
typedef void (THIS *SelectMenu)(void*,int*);
typedef u8 (THIS *Allowed)(void*);
typedef void (THIS *SaveFocus)(void*,void*);
typedef int* (THIS *ReadButton)(void*,int*);
static Deploy deploy;
static SelectMenu selectMenu;
static Allowed playable;
static SaveFocus saveFocus;
static u8 *baseExe;
static u32 tab,previousGenre,previousIndex,tabTag,card,holding,opening,menuTick,lastMusic;
static u32 exitFocus,leaving,leaveAt,exitHeld;
static void requestFor(int cmd,u32 room) {
    bus[FORROOM]=room;
    bus[MUSIC]=(u32)cmd;
    bus[REQUEST]++;
}
static void request(int cmd) {
    requestFor(cmd,cmd>0 ? 0 : bus[ROOM]);
}
static int decideKey(int key){return key==4 || key==5 || key==77;}
static int live(u32 t) {
    return bus[STAGE] && t-bus[BEAT]<1500 && t-bus[UIBEAT]<1500;
}
static void show(u32 view,u32 focus,u32 kind,u32 t) {
    bus[FOCUS]=focus; bus[KIND]=kind; bus[VIEW]=view; bus[VIEWTICK]=t;
}
static u32 count(u8 *p,u32 stride,u32 limit) {
    u32 lo=WORD_AT(p,0),hi=WORD_AT(p,4),cap=WORD_AT(p,8);
    if (!lo || lo>hi || hi>cap || (hi-lo)%stride || (hi-lo)/stride>limit) return 0;
    return (hi-lo)/stride;
}
#include "Native.h"
#include "Score.h"
#include "Prompt.h"
static u32 manualFocus,notified,undo,pressed,pressTime,joinTime,inviteTime,inviteId;
static u32 asking,nativeQuestion,questionArmed,hostPressed,cancelling;
static void dismiss(u8 *m){
    promptClose(m);
    promptChoiceBar(m,0);
    bus[NATIVE_BAR]=asking=nativeQuestion=questionArmed=0;
}
static int validRow(u8 *m,u32 g,u32 i){
    if(g>=count(m+0xb48,4,2048)) return 0;
    u32 folder=WORD_AT(PTR_AT(m,0xb48),4*g);
    if(folder>=count(m+0xb3c,44,2048)) return 0;
    return i<count(PTR_AT(m,0xb3c)+44*folder+32,284,65536);
}
/* Visible genre order indexes the complete folder vector. Do not assume a
   fixed sort, number of songs, or direct equivalence between the two IDs. */
static int locate(u8 *m,u32 id,u32 *genre,u32 *index) {
    u32 n=count(m+0xb48,4,2048),folders=count(m+0xb3c,44,2048);
    if (!id || !n || !folders) return 0;
    for (u32 i=0;i<n;i++) {
        u32 g=WORD_AT(PTR_AT(m,0xb48),i*4);
        if (g>=folders) continue;
        u8 *v=PTR_AT(m,0xb3c)+44*g+32;
        u32 rows=count(v,284,65536);
        for(u32 j=0;j<rows;j++) {
            u8 *song=PTR_AT(v,0)+284*j;
            /* Exclude random, real network entries and special game modes. */
            if(WORD_AT(song,0)!=id || song[6]==0 || song[6]==1 || song[6]==2 ||
               song[6]==10 || song[6]==11 || song[6]==17) continue;
            *genre=i; *index=j;
            return 1;
        }
    }
    return 0;
}
static void refresh(u8 *m,u32 g,u32 i,void *manager) {
    deploy(m,g,g,i);
    if(playable(m+0x564)) saveFocus(manager,m+0x564);
}
#include "Phone.h"
static int musicKey(u8 *m,void *manager,int key,u32 t) {
    promptKey=key;
    if(lastMode==2){promptCancelBar(0,0);bus[NATIVE_BAR]=0;}
    u32 id=WORD_AT(m,0x564),kind=m[0x56a],room=bus[ROOM],wanted=bus[CHUID];
    int invite=room && !bus[OWNER] && bus[STAGE]==2;
    if(t-lastMusic>1400 || lastMode!=1) { tab=0;lastObj=0; }
    lastMusic=t;
    card=holding=opening=undo=pressed=hostPressed=exitFocus=leaving=exitHeld=0;
    if(!invite) notified=0;
    if(!room || bus[MANUAL_ROOM]!=room) manualFocus=0;
    /* A desktop invite can originate on either cabinet. The owner can
       move once, on an idle frame. A guest must first accept the dialog. */
    if(room && room==bus[MANUAL_ROOM] && bus[OWNER] && room!=manualFocus &&
       !asking && key==-1 && bus[STAGE]==2 && !bus[ARM]){
        u32 g,i;
        manualFocus=room;
        if(id!=wanted){
            u32 oldG=WORD_AT(m,0xec),oldI=WORD_AT(m,0xf0);
            if(locate(m,wanted,&g,&i)){
                refresh(m,g,i,manager);
                if(WORD_AT(m,0x564)!=wanted && validRow(m,oldG,oldI))refresh(m,oldG,oldI,manager);
            }
            if(WORD_AT(m,0x564)!=wanted){
                request(CANCEL);show(MISSING,id,kind,t);return -1;
            }
            id=wanted;kind=m[0x56a];tab=0;lastObj=0;cue(0x48);
        }
    }
    if(asking && (!invite || asking!=room)){
        dismiss(m);key=-1;
    }
    if(tab && tabTag!=room) {
        if(tab==SONG && validRow(m,previousGenre,previousIndex))
            refresh(m,previousGenre,previousIndex,manager);
        tab=0;lastObj=0;
        id=WORD_AT(m,0x564);kind=m[0x56a];
    }
    if(tab && (key==LEFT || key==RIGHT)) {
        if(tab==SONG && validRow(m,previousGenre,previousIndex))
            refresh(m,previousGenre,previousIndex,manager);
        tab=0;
        show(0,0,0,t);cue(0x44);lastObj=0;
        surface(0,0,0);
        return -1;
    }
    /* Resolve on this machine. A song pointer never survives a frame.
       Merely receiving or rejecting a request must not move the carousel. */
    if(invite && !asking && !tab && (notified!=room || key==GENRE)){
        u32 g,i;
        notified=room;cue(0x10c);
        if(locate(m,wanted,&g,&i)){
            u32 folder=WORD_AT(PTR_AT(m,0xb48),4*g);
            u8 *row=PTR_AT(PTR_AT(m,0xb3c)+44*folder+32,0)+284*i;
            asking=room;
            nativeQuestion=promptOpen(m,row,room,t);
            if(nativeQuestion && !(bus[DETAIL_FLAGS]&2)) scoreShow(promptDialog,row);
            questionArmed=key==-1;
        } else {
            tab=MISSING;tabTag=room;
        }
        key=promptKey=-1;
    }
    if(asking){
        int choice=nativeQuestion?promptPoll(m,room,t):0;
        if(choice<0){
            promptClose(m);nativeQuestion=0;
            questionArmed=0;choice=0;
        }
        int nativeKeys=nativeQuestion || promptChoiceBar(m,1);
        bus[NATIVE_BAR]=nativeKeys;
        if(!nativeQuestion && questionArmed){
            if(key==PROMPT_YES || (!nativeKeys && (key==LEFT || key==DECIDE || key==4))) choice=1;
            if(key==PROMPT_NO || (!nativeKeys && key==RIGHT)) choice=2;
        }
        if(!questionArmed) choice=0;
        if(!choice){
            if(key==-1) questionArmed=1;
            dirty(m,1,WORD_AT(m,0xaf0),0,1);
            surface(nativeQuestion?INVITE_HEADER:INVITED,4,wanted);
            show(MATCH,id,kind,t);
            return -1;
        }
        dismiss(m);
        lastObj=0;
        if(choice==2){
            cue(0x44);request(CANCEL);surface(0,0,0);show(0,id,kind,t);
            return -1;
        }
        u32 g,i;
        previousGenre=WORD_AT(m,0xec);
        previousIndex=WORD_AT(m,0xf0);
        tabTag=room;tab=MISSING;
        if(locate(m,wanted,&g,&i)) {
            refresh(m,g,i,manager);
            id=WORD_AT(m,0x564);
            if(id==wanted){tab=SONG;cue(0x48);}
            else if(validRow(m,previousGenre,previousIndex)) refresh(m,previousGenre,previousIndex,manager);
        }
        key=-1;
    }
    if(tab==SONG && id!=wanted) tab=0;
    if(dirty(m,1,WORD_AT(m,0xaf0),tab,invite) && tab==SONG) oneSong(m);
    u32 mode=tab==SONG?FOUND:tab==MISSING?NOT_FOUND:kind==1 && !invite?NO_ROOM:0;
    surface(mode,4,invite?wanted:0);
    show(tab ? tab : kind==1 ? MATCH : 0,id,kind,t);
    if(tab==MISSING) return -1;
    if(tab && (key==GENRE || key==DECIDE || key==4 || key==77)) {
        surface(0,0,0);tab=0;lastObj=0;
    }
    return key;
}
static void present(u8 *m,u32 id,u32 state,u32 view,u32 t) {
    u32 slot=WORD_AT(m,0xcc);
    show(view,id,slot,t);
    int restore=lastObj==m && lastMode==2 && lastState;
    if(dirty(m,2,slot,state+card*16,id)){
        if(state || restore) menuBar(m,state,card,id);
        else surface(0,0,0);
    }
}
static ReadButton readButton;
static Allowed timeout;
#ifdef TEST_HOST
static int testNotice;
EXPORT void testMenuNotice(int on){testNotice=on;}
#endif
/* This is the same read-only notice check used by MATE's menu button
   poll. A stock popup owns the entire screen, including the touch strip. */
static int nativeNotice(u8 *m){
    if(m[0xf4] || m[0xf5] || m[0x170] || m[0x118]) return 1;
#ifdef TEST_HOST
    return testNotice;
#else
    typedef u8 (THIS *NoticeClosed)(void *,u8 *);
    u8 ignored;
    return layoutSite && !((NoticeClosed)AT(0xcb33e0))(PTR_AT(m,0x68),&ignored);
#endif
}
static void yieldMenu(void){
    surface(0,0,0);
    bus[NATIVE_BAR]=0;
    lastObj=0;
}
/* This callback runs just before the button poll on every idle frame.
   Leave the installed controls alone for as long as they belong to this
   visible menu only. Stock resets its own layout on a real slot change. */
static void THIS menuLayout(u8 *m){
    u32 t=GetTickCount();
    if(bus && m && lastObj==m && lastMode==2 && t-menuTick<1500 && live(t) &&
       WORD_AT(m,0x10c)==WORD_AT(m,0x110) && !nativeNotice(m)){
        u32 slot=WORD_AT(m,0xcc);
        int guest=holding && holding==bus[ROOM] && !bus[OWNER] && slot==3 &&
                  bus[NATIVE_BAR] && bus[MODE]==LOCKED && promptBars[1].owner==m;
        int host=card && slot<=1 && bus[POS]==4 && lastState>=16;
#ifndef TEST_HOST
        u8 *view=PTR_AT(m,0x68),*buttons=promptButtons(view);
        if(guest && (!buttons || promptBars[1].view!=view ||
           WORD_AT(PTR_AT(view,8),0x198)!=PROMPT_CANCEL_GROUP ||
           WORD_AT(buttons,0x1a0)!=PROMPT_CANCEL_SET)) guest=0;
        if((guest || host) && view && PTR_AT(view,8) && !timeout(view)) return;
#else
        if(guest || host){trace[guest?28:27]++;return;}
#endif
    }
#ifndef TEST_HOST
    ((Drain)AT(0xccf6d0))(m);
#else
    trace[26]=WORD_AT(m,0xcc)!=0;
#endif
}
static int menuKey(u8 *m,u32 id,int key,u32 t) {
    if(asking) dismiss(0);
    u32 slot=WORD_AT(m,0xcc),room=bus[ROOM],stage=bus[STAGE];
    int linked=room && bus[CHUID]==id;
    int confirm=decideKey(key);
    if(t-menuTick>1500 || lastMode!=2){
        card=pressed=hostPressed=exitFocus=leaving=exitHeld=0;lastObj=0;bus[SLIDE_AT]=0;
    }
    int fresh=confirm && !hostPressed;
    hostPressed=confirm;
    if(!room || room!=cancelling) cancelling=0;
    if(bus[NATIVE_BAR] && !(holding && holding==room && linked && slot==3 && !bus[OWNER])){
        promptCancelBar(m,0);
        bus[NATIVE_BAR]=0;
        if(key==PROMPT_CANCEL) key=-1;
    }
    menuTick=t;
    if(lastMode!=2) surface(0,0,0);
    if(WORD_AT(m,0x10c)!=WORD_AT(m,0x110)) {
        if(holding || opening) request(CANCEL);
        promptCancelBar(m,0);bus[NATIVE_BAR]=0;
        card=holding=opening=undo=exitFocus=leaving=exitHeld=0;lastObj=0;surface(0,0,0);
        return key;
    }
    if(nativeNotice(m)){
        if(bus[NATIVE_BAR]) promptCancelBar(m,0);
        yieldMenu();
        return key;
    }
    // A leave click never doubles as an OK on GAME START. Also guard the
    // short interval before the launcher acknowledges the tagged cancellation.
    if(exitHeld) {
        if(confirm) return -1;
        exitHeld=0;
    }
    if(leaving){
        if(leaving==room && t-leaveAt<1200) return -1;
        leaving=0;
    }
    if(slot>1) card=0;
    if(holding && holding==room && !linked) request(CANCEL);
    if(room || inviteId!=id || t-inviteTime>800 || !card) inviteId=0;
    if(holding!=room || !linked) holding=0;
    if(undo!=room || !linked || stage==2) undo=0;
    if(opening!=room || !linked || stage==2) opening=0;
    int guestExit=linked && !bus[OWNER] && stage==2 && !bus[ARM] &&
                  !bus[GO] && !holding && !undo && slot<=2;
    if(exitFocus && (!card || !guestExit || room!=exitFocus)){
        // The host may revoke or replace an invitation while this tile
        // is focused. Never reinterpret that press as a fresh host offer.
        exitFocus=0;
        if(card){
            card=0;menus(m);yieldMenu();show(0,id,slot,t);
            if(confirm) exitHeld=1;
            return -1;
        }
    }
    if(room && !bus[OWNER] && slot==3 && linked){
        /* The stock decide action must still work if another layout was
           restored by MATE during the transition to the cancel strip. */
        int action=confirm || (holding && key==PROMPT_CANCEL);
        int edge=action && !pressed && (!pressTime || t-pressTime>=180);
        pressed=action;
        if(edge) pressTime=t;
        if(bus[GO]==room && bus[ARM]==room) {
            promptCancelBar(m,0);bus[NATIVE_BAR]=0;
            holding=undo=0;present(m,id,0,0,t);return 4;
        }
        if(!undo && !holding && stage==3){holding=room;cue(0x10d);}
        if(holding && stage==2 && t-joinTime>900) holding=0;
        if(edge && !undo){
            if(holding){
                holding=0;undo=room;request(UNREADY);cue(0x44);
            } else if(stage==2){
                holding=room;joinTime=t;request(JOIN);cue(0x48);
            }
        }
        if(holding) bus[NATIVE_BAR]=promptCancelBar(m,1);
        else if(bus[NATIVE_BAR]){promptCancelBar(m,0);bus[NATIVE_BAR]=0;}
        present(m,id,holding?LOCKED:CAN_JOIN,holding?WAITING:READY_HINT,t);
        return holding || confirm || undo || key==PROMPT_CANCEL ? -1 : key;
    }
    if(room && !bus[OWNER] && !guestExit) {
        card=0;present(m,id,0,slot==3?WRONG:0,t);return key;
    }
    if(linked && slot==3 && stage==3 && (confirm || opening || bus[GO]==room)){
        if(!opening && !bus[GO]) {opening=room;request(START);}
        return bus[GO]==room && bus[ARM]==room ? 4 : -1;
    }
    if(!id || id>=1000000 || slot>4) {present(m,id,0,0,t);return key;}
    u32 state=guestExit ? LEAVE_LINK : stage==5 || (room && !linked) ? UNAVAILABLE :
              !room && !inviteId ? OFFER : stage==3 ? CAN_START : RECRUIT;
    if(card && !guestExit && linked && bus[GO]==room && bus[ARM]==room){
        int start=3;selectMenu(m,&start);
        card=opening=0;present(m,id,0,0,t);return 4;
    }
    if(key==LEFT || key==RIGHT){
        /* Active recruitment owns both arrows. A single new decide press
           cancels before ready, or starts after the other cabinet is ready. */
        if(card && !guestExit && (linked || inviteId || opening || cancelling)){
            present(m,id,opening?STARTING:state,HOST_CARD,t);
            return -1;
        }
        int enter=!card && ((slot==1 && key==LEFT) || (slot==0 && key==RIGHT));
        int step=enter || (card && ((slot==1 && key==RIGHT) || (slot==0 && key==LEFT)));
        present(m,id,state,card?(guestExit?EXIT_CARD:HOST_CARD):slot==1 && !guestExit?HOST_HINT:0,t);
        if(step || card || (slot>0 && key==LEFT) || (slot<4 && key==RIGHT)){
            slide(m,key,step,t);
            if(step) cue(0x44);
            card=enter;exitFocus=enter && guestExit?room:0;
            /* Let stock motion finish on the existing nine slots. Redraw
               the shifted slot contents at the next idle input callback. */
            lastObj=0;
        }
        return step?-1:key;
    }
    if(!card){
        /* Give the native menu the screen on the initiating frame, even
           when its popup stops polling this menu until the player exits. */
        if(confirm || key==15 || key==36) yieldMenu();
        else present(m,id,state,slot==1 && !guestExit?HOST_HINT:0,t);
        return key;
    }
    if(guestExit){
        present(m,id,LEAVE_LINK,EXIT_CARD,t);
        if(fresh && exitFocus==room && bus[ROOM]==room && !bus[OWNER] &&
           bus[CHUID]==id && bus[STAGE]==2 && !bus[ARM] && !bus[GO]){
            requestFor(CANCEL,room);
            leaving=room;leaveAt=t;exitHeld=1;
            card=exitFocus=pressed=undo=0;
            // Only move focus within the existing menu. Do not redeploy
            // a song, alter difficulty, or synthesize a start action.
            int start=3;
            selectMenu(m,&start);
            menus(m);yieldMenu();show(0,id,WORD_AT(m,0xcc),t);cue(0x44);
        }
        return -1;
    }
    if(fresh && linked && stage==2 && !opening && !cancelling){
        request(CANCEL);cancelling=room;cue(0x44);
    }
    if(fresh && !room && !inviteId && state==OFFER) {
        request((int)id);cue(0x48);state=RECRUIT;inviteTime=t;inviteId=id;
    }
    if(fresh && linked && stage==3 && bus[ARM]==room && !opening && !cancelling) {
        opening=room;request(START);cue(0x48);
    }
    if(state==CAN_START && lastState==RECRUIT+16) cue(0x10d);
    present(m,id,opening?STARTING:state,room && !linked?WRONG:HOST_CARD,t);
    return -1;
}
static int * __attribute__((used,noinline)) input(void *view,int *key,u8 *obj,int menu) {
    readButton(view,key);
    u32 t=GetTickCount();
    if(!obj || !view || PTR_AT(obj,0x68)!=view || !PTR_AT(view,8)) return key;
    u8 *manager=PTR_AT(baseExe,0x18b969c);
    u8 *selected=manager && PTR_AT(manager,4) ? PTR_AT(manager,4)+0x1638:0;
    int linked=live(t);
    int valid=(linked || phoneLive(t)) && selected && !timeout(view) && (!menu || playable(selected));
    if(phonePoll(menu?0:obj,manager,*key,t,!menu && valid)) {
        *key=-1;return key;
    }
    if(!linked || !valid) {
        if(asking && menu) dismiss(0);
        if(!menu){if(asking) dismiss(selected?obj:0);notified=0;}
        else if(bus[NATIVE_BAR]) {promptCancelBar(selected?obj:0,0);bus[NATIVE_BAR]=0;}
        if(lastObj==obj && lastMode==(menu?2u:1u)) {
            if(menu && lastState && selected) menus(obj);
        }
        surface(0,0,0);
        if(menu && exitHeld && decideKey(*key)) *key=-1; else exitHeld=0;
        lastObj=0;tab=card=holding=opening=undo=hostPressed=inviteId=exitFocus=leaving=0;
        return key;
    }
    if(menu) *key=menuKey(obj,WORD_AT(selected,0),*key,t);
    else *key=musicKey(obj,manager,*key,t);
    return key;
}
/* Two thiscall input reads. The enclosing music and submenu callbacks
   retain their respective Impl in EDI and ESI at these exact call sites. */
#define ADAPTER(name,reg,mode) \
static __attribute__((naked)) void name(void) { \
    __asm__("pushl $" mode "\n pushl %" reg "\n pushl 12(%esp)\n pushl %ecx\n call _input\n addl $16,%esp\n ret $4"); \
}
ADAPTER(musicInput,"edi","0")
ADAPTER(menuInput,"esi","1")
API int FlushInstructionCache(Handle,const void*,u32);
static u8 *callSite[3];
static u32 saved[3];
static int change(int i,u32 from,u32 to) {
    u32 old,discard;
    u8 *site=callSite[i];
    if(!site || site[0]!=0xe8 || WORD_AT(site,1)!=from ||
       !VirtualProtect(site,5,0x40,&old)) return 0;
    WORD_AT(site,1)=to;
    FlushInstructionCache((Handle)-1,site,5);
    VirtualProtect(site,5,old,&discard);
    return 1;
}
static u32 delta(int i) { return (i==2?(u32)finalFrame:(u32)(i?menuInput:musicInput))-(u32)(callSite[i]+5); }
static int installSelect(u8 *base) {
    baseExe=base;
    if(!nativeSupported()) return 0;
    callSite[0]=base+0x8bd810; callSite[1]=base+0x8cbebc;
    /* Both reads go through the linker jump entry before cb2de0. */
    u8 *buttonEntry=base+0x2a289;
    if(buttonEntry[0]!=0xe9 || buttonEntry+5+(int)WORD_AT(buttonEntry,1)!=base+0x8b2de0) return 0;
    for(int i=0;i<2;i++) {
        saved[i]=WORD_AT(callSite[i],1);
        if(callSite[i][0]!=0xe8 || callSite[i]+5+(int)saved[i]!=buttonEntry ||
            WORD_AT(callSite[i],5)!=(i?0xe8684e8b:0x8d684f8b)) return 0;
    }
    if(WORD_AT(base,0x8c24b0)!=0x2474ff56 || WORD_AT(base,0x8cdeb0)!=0x245c8b53 ||
       WORD_AT(base,0x7713b0)!=0xf18b5653 || WORD_AT(base,0x711360)!=0x0504418b ||
       WORD_AT(base,0x71d5b0)!=0x24748b56 || WORD_AT(base,0x8b3800)!=0x8a08418b ||
       WORD_AT(base,0x8bd90d)!=0x056abf80 || WORD_AT(base,0x8cbf1b)!=0x1024448b) return 0;
    deploy=(Deploy)(base+0x8c24b0);selectMenu=(SelectMenu)(base+0x8cdeb0);
    playable=(Allowed)(base+0x7713b0);saveFocus=(SaveFocus)(base+0x71d5b0);
    readButton=(ReadButton)buttonEntry;timeout=(Allowed)(base+0x8b3800);
    /* The render queue query immediately before IDirect3DDevice9::EndScene. */
    callSite[2]=AT(0xe576a6);
    saved[2]=WORD_AT(callSite[2],1);
    u8 *entry=callSite[2]+5+(int)saved[2];
    if(*callSite[2]!=0xe8 || entry!=AT(0x4589e0) || *entry!=0xe9 ||
       entry+5+(int)WORD_AT(entry,1)!=AT(0xe5bc70)) return 0;
    drain=(Drain)entry;
    for(int i=2;i>=0;i--){
        if(change(i,saved[i],delta(i))) continue;
        for(int j=i+1;j<3;j++) change(j,delta(j),saved[j]);
        return 0;
    }
    promptInstall(base);
    return 1;
}
#ifdef TEST_HOST
/* A private, non-executable copy of the local text section, never run. */
EXPORT int verifySelect(u8 *data) {
    if(!installSelect(data))return 0;
    promptRemove();
    return change(2,delta(2),saved[2]) && change(1,delta(1),saved[1]) && change(0,delta(0),saved[0]);
}
/* Test the normal track behind the identically titled WORLD'S END entry. */
static u8 musicObj[0xc00],subObj[0x200],songRow[3*284];
static u32 order[9];
static u8 folders[9*44],matching[284];
static void THIS mockDeploy(void *p,u32 a,u32 b,u32 i) {
    if(a==b && i<(a==4?1u:3u)) {
        WORD_AT(p,0x564)=a==4?0:WORD_AT(songRow,i*284);
        ((u8*)p)[0x568]=songRow[i*284+4];
        WORD_AT(p,0xf0)=i;
        WORD_AT(p,0xec)=WORD_AT(p,0xaf0)=a;
        ((u8*)p)[0x56a]=(a==4?1:3);
    }
}
static u8 THIS mockCheck(void *p){return p!=0;}
static void THIS mockSave(void *m,void *row){(void)m;(void)row;}
static void THIS mockSelect(void *m,int *v){WORD_AT(m,0xcc)=WORD_AT(m,0xe0)=*v;}
EXPORT int testChart(void) {return musicObj[0x568]+256*songRow[568+4];}
EXPORT int panel(int menu,u32 position,u32 id,int key) {
    u32 t=GetTickCount();
    if(!bus || (!live(t) && !phoneLive(t) && !phoneQuestion && !phoneSession)) return key;
    selectMenu=mockSelect;deploy=mockDeploy;playable=mockCheck;saveFocus=mockSave;
    if(menu) {
        if(phonePoll(0,0,key,t,0)) return -1;
        if(!live(t)) return key;
        WORD_AT(subObj,0xcc)=position;
        for(u32 i=0;i<9;i++) WORD_AT(subObj,0xd0+i*4)=position+i-4<7?position+i-4:7;
        menuLayout(subObj);
        int r=menuKey(subObj,id,key,t);
        if(WORD_AT(subObj,0xe0)!=WORD_AT(subObj,0xcc)) trace[23]++;
        return r;
    }
    PTR_AT(musicObj,0xb48)=(u8*)order;PTR_AT(musicObj,0xb4c)=PTR_AT(musicObj,0xb50)=(u8*)(order+9);
    PTR_AT(musicObj,0xb3c)=folders;PTR_AT(musicObj,0xb40)=PTR_AT(musicObj,0xb44)=folders+sizeof(folders);
    matching[6]=1;
    for(u32 i=0;i<9;i++) {
        u8 *v=folders+44*i;
        order[i]=i;
        WORD_AT(musicObj,0xaf4+i*8)=i;
        PTR_AT(v,32)=i==4?matching:songRow;
        PTR_AT(v,36)=PTR_AT(v,40)=PTR_AT(v,32)+(i==4?sizeof(matching):sizeof(songRow));
    }
    WORD_AT(musicObj,0xec)=WORD_AT(musicObj,0xaf0)=position==1?4:position==6?5:0;
    WORD_AT(songRow,0)=2399;songRow[6]=3;
    WORD_AT(songRow,284)=8314;songRow[284+6]=3;
    WORD_AT(songRow,568)=2477;songRow[568+6]=3;
    WORD_AT(musicObj,0x564)=id;musicObj[0x56a]=(u8)position;
    if(phonePoll(musicObj,0,key,t,1)) return -1;
    if(!live(t)) return key;
    int r=musicKey(musicObj,0,key,t);
    for(u32 i=0;i<9;i++) if(WORD_AT(musicObj,0xaf4+i*8)!=i) trace[23]++;
    return r;
}
#endif
