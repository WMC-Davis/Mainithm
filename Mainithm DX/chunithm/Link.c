/* AppleChu x86 module for MATE. No CRT. Native Play callback and two menu input reads. No file patches. */
typedef unsigned int u32;
typedef unsigned char u8;
typedef long long i64;
typedef void *Handle;
#define API __attribute__((dllimport,stdcall))
#define EXPORT __attribute__((dllexport))
#define THIS __attribute__((thiscall))
API Handle GetModuleHandleW(void*);
API Handle CreateFileMappingW(Handle,void*,u32,u32,u32,const unsigned short*);
API void *MapViewOfFile(Handle,u32,u32,u32,u32);
API int UnmapViewOfFile(void*);
API int CloseHandle(Handle);
API int VirtualProtect(void*,u32,u32,u32*);
API int QueryPerformanceCounter(i64*);
API u32 GetTickCount(void);
API u32 GetCurrentProcessId(void);

typedef void (THIS *Update)(void*,int);
static Update original;
#ifndef TEST_HOST
static Update *slot;
#endif
static Handle mapping;
static volatile u32 *bus;
static void *solo;
static u32 waiting, since, released;
static i64 readyAt;
enum { BEAT, STAGE, ARM, MAI1, MAI2, COMMIT, TARGET, PID=8, PLUGIN,
       REQUEST, MUSIC, READY, DONE, RESULT, ACTUAL, AUDIO_TAG=17, AUDIO };
/* Same word offsets as Bridge.cs. On this x86 target volatile writes to
   the mapping are ordered. Odd versions hide the two halves of each QPC. */
enum { GATE_REV=1320120, GATE_TAG, GATE_RESULT, GATE_STAMP,
       GATE_READY=1320124, GATE_TARGET=1320126, GATE_ACTUAL=1320128, GATE_AUDIO=1320130,
       PHONE_REV=1320132, SAMPLE_SEQ, SAMPLE_ID, SAMPLE_ASK, SAMPLE_RESULT, SAMPLE_STAMP };
static u32 beginSample(int index){
    u32 version=(bus[index]&~1u)+1u;
    if(version==0xffffffffu)version=1;
    bus[index]=version;
    return version+1;
}

#include "../out/version.h"
#include "Select.h"
static i64 now(void) { i64 t=0; QueryPerformanceCounter(&t); return t; }
static void put(int idx, i64 value) {
    bus[idx]=(u32)value;
    bus[idx+1]=(u32)((unsigned long long)value >> 32);
}
static int finish(u32 tag, u32 reason) {
    i64 actual=now();
    put(ACTUAL,actual);
    bus[RESULT]=reason;
    if(tag){
        u32 version=beginSample(GATE_REV);
        bus[GATE_TAG]=tag;bus[GATE_RESULT]=reason;bus[GATE_STAMP]=GetTickCount();
        put(GATE_READY,readyAt);
        put(GATE_TARGET,bus[COMMIT]==tag?((i64)bus[TARGET+1]<<32)|bus[TARGET]:0);
        put(GATE_ACTUAL,actual);put(GATE_AUDIO,0);
        bus[GATE_REV]=version;
    }
    bus[DONE]=tag;
    released=reason ? 0 : tag;
    waiting=0;
    return 0;
}
static int hold(void) {
    u32 tag=bus[ARM], ms=GetTickCount();
    if (!tag || bus[DONE]==tag) { waiting=0; return 0; }
    if (waiting!=tag) {
        waiting=tag;
        since=ms;
        readyAt=now();
        bus[READY]=tag;
    }
    if (ms-since>=20000) return finish(tag,1);
    if (bus[COMMIT]==tag) {
        i64 target=((i64)bus[TARGET+1]<<32)|bus[TARGET];
        if (now()>=target) return finish(tag,0);
    } else if (!bus[STAGE] || ms-bus[BEAT]>=1500) return finish(tag,1);
    return bus[ARM]==tag;
}
static void THIS onUpdate(void *table,int state) {
    int *game=*(int**)((u8*)table+0x100);
    if (state==14 && released) {
        i64 audio=now(); /* First SmpWait update, not an audio onset measurement. */
        put(AUDIO,audio);
        bus[AUDIO_TAG]=released;
        if(bus[GATE_TAG]==released && bus[GATE_REV]){
            u32 version=beginSample(GATE_REV);
            put(GATE_AUDIO,audio);
            bus[GATE_REV]=version;
        }
        released=0;
    }
    original(table,state);
    if (state==11) {
        waiting=released=0;
        readyAt=0;
        solo=game[5]==13 ? game : 0; /* Ready -> ReadyGo. Party goes via state 12. */
#ifndef TEST_HOST
        // Also verify the chosen track at the play gate, even on GUI fallback.
        if(solo && bus[ARM] && bus[CARD]) {
            u8 *manager=PTR_AT(baseExe,0x18b969c);
            if(manager && PTR_AT(manager,4)) {
                u8 *selected=PTR_AT(manager,4)+0x1638;
                if(playable(selected)) {
                    bus[OBSERVED]=WORD_AT(selected,0);
                    if(bus[OBSERVED]!=bus[CHUID]) { finish(bus[ARM],2);solo=0; }
                }
            }
        }
#endif
        if (!solo && game[5]==12 && bus[ARM]) finish(bus[ARM],3);
    } else if (state==12) solo=0;
    else if (state==13 && game==solo && game[5]==14) {
        if (hold()) game[5]=-1; /* Defer next state, keep native per-frame updates. */
        else solo=0;
    }
    /* Keep phone work outside the synchronization gate and its timestamps. */
    if(bus[PHONE_BEAT] || phoneSession || phonePlayed) phonePlay(GetTickCount());
}

#ifndef TEST_HOST
static int replaceSlot(Update before, Update after) {
    u32 old,discard;
    if (!slot || *slot!=before || !VirtualProtect(slot,4,4,&old)) return 0;
    if (*slot==before) *slot=after;
    VirtualProtect(slot,4,old,&discard);
    return *slot==after;
}
static int supported(u8 *base) {
    const u8 dispatch[]={0x8b,0x44,0x24,0x04,0x8b,0xd1,0x83,0xf8,0x14,0x77,0x0f,0x8b,0x8a,0,1,0,0,0x8d,4,0x40,0x8b,0x44,0x82,8,0xff,0xd0,0xc2,4,0};
    const u8 next[]={0x3c,1,0x75,7,0xc7,0x46,0x14,0x0e,0,0,0,0x5e,0xc3};
    u8 *pe=base+*(u32*)(base+60);
    if (*(u32*)pe!=0x4550 || *(u32*)(pe+8)!=0x6a0a7162 || *(u32*)(pe+80)!=0x1e9e000) return 0;
    for (u32 i=0;i<sizeof dispatch;i++) if (base[0x9d6920+i]!=dispatch[i]) return 0;
    for (u32 i=0;i<sizeof next;i++) if (base[0x9d4252+i]!=next[i]) return 0;
    slot=(Update*)(base+0x1525168);
    original=(Update)(base+0x4228f);
    return *slot==original && *(void**)(base+0x9d35ee)==base+0x573f6 &&
        *(void**)(base+0x9d3550)==base+0x5a1f0;
}
EXPORT const char *chumod_name(void) { return "Mainithm"; }
EXPORT const char *chumod_version(void) { return MAINITHM_VERSION; }
EXPORT int chumod_init(void *api,void *config) {
    (void)api; (void)config;
    if (mapping) return 0;
    if (!supported((u8*)GetModuleHandleW(0))) return 1;
    mapping=CreateFileMappingW((Handle)-1,0,4,0,5300000,L"Local\\MainithmV14_Chu");
    if (!mapping) return 2;
    bus=MapViewOfFile(mapping,6,0,0,5300000);
    if (!bus || !replaceSlot(original,onUpdate)) {
        if (bus) UnmapViewOfFile((void*)bus);
        CloseHandle(mapping);
        mapping=0;
        return 3;
    }
    bus[GATE_REV]=bus[PHONE_REV]=0;
    phoneReset();
    bus[CARD]=installSelect((u8*)GetModuleHandleW(0));
    bus[PID]=GetCurrentProcessId();
    bus[PLUGIN]=2;
    return 0;
}
EXPORT void chumod_shutdown(void) {
    if (!mapping) return;
    if(bus[CARD]) {
        promptRemove();
        change(1,delta(1),saved[1]);change(0,delta(0),saved[0]);
        change(2,delta(2),saved[2]);dropSurface();bus[CARD]=0;
    }
    replaceSlot(onUpdate,original);
    phoneReset();
    bus[PLUGIN]=0;
    UnmapViewOfFile((void*)bus);
    CloseHandle(mapping);
    mapping=0;
}
#else
/* Exercise the same callback and shared memory in a 32-bit test process. */
static void THIS fake(void *table,int state) {
    int *game=*(int**)((u8*)table+0x100);
    game[5]=state==11 ? game[0] : 14;
}
EXPORT int exercise(int state,int next) {
    static int game[6];
    static void *table[65];
    if (!mapping) {
        mapping=CreateFileMappingW((Handle)-1,0,4,0,5300000,L"Local\\MainithmV14_Chu_Test");
        bus=MapViewOfFile(mapping,6,0,0,5300000);
        if (!bus) return -99;
        original=fake;
        table[64]=game;
    }
    game[0]=next;
    onUpdate(table,state);
    return game[5];
}
#endif


