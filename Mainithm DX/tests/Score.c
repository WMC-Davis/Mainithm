/* Freestanding x86 test for the public MATE layout in Score.h.
   Compile with tests/Score.ps1. Functions in the supplied sample never run. */
typedef unsigned char u8;
typedef unsigned int u32;
#define THIS __attribute__((thiscall))
#define EXPORT __attribute__((dllexport))
#define PTR_AT(p,i) (*(u8**)((u8*)(p)+(i)))
#define WORD_AT(p,i) (*(u32*)(sample((u8*)(p))+(i)))
#define AT(va) resolve(va)
static u8 *resolve(u32 va);
static u8 *sample(u8 *p);
#include "../chunithm/Score.h"

static u8 row[284],dialog[12],impl[512],manager[8],*active,*file;
static u32 frames[128],visible[128],value,playCount,highScore,grade,clear,chain,fc,aj,bad;
static int correct(void *p,const u8 *c){
    if(p!=row || *c!=3) bad++;
    return 1;
}
static u32 ranks(void){return 14;}
static u32 difficulty(void){return 6;}
static u32 THIS score(void *p,const u8 *c){correct(p,c);return highScore;}
static u32 THIS plays(void *p,const u8 *c){correct(p,c);return playCount;}
static u32 THIS fullChain(void *p,const u8 *c){correct(p,c);return chain;}
static u8 THIS lamp(void *p,const u8 *c){correct(p,c);return clear;}
static u8 THIS combo(void *p,const u8 *c){correct(p,c);return fc;}
static u8 THIS justice(void *p,const u8 *c){correct(p,c);return aj;}
static u8 THIS perfect(void *p,const u8 *c){correct(p,c);return highScore==1010000;}
static u32 *THIS rank(void *p,u32 *result,const u8 *c){correct(p,c);*result=grade;return result;}
static void THIS show(void *p,u32 box,u32 cast,u32 on){
    if(p!=impl+0x68 || box!=0x1010008 || cast<0x2010001 || cast>=0x2010080) bad++;
    else visible[cast&127]=on;
}
static void THIS pattern(void *p,u32 box,u32 cast,u32 frame,u32 flags){
    if(p!=impl+0x68 || box!=0x1010008 || cast<0x2010001 || cast>=0x2010080 || flags) bad++;
    else frames[cast&127]=frame;
}
static void THIS number(void *p,u32 box,u32 cast,u32 n,double time,u32 flags){
    if(p!=impl+0x68 || box!=0x1010008 || cast!=0x2010025 || time || flags) bad++;
    value=n;
}

static const struct {u32 va;void *stub;} hooks[]={
 {0xb70050,score},{0xb70950,plays},{0xb70ac0,rank},{0xb70b60,lamp},{0xb71760,combo},
 {0xb71270,justice},{0xb70fc0,perfect},{0xb6ffe0,fullChain},{0x10b8530,ranks},
 {0x10a20d0,difficulty},{0xba7860,pattern},{0xba7a40,show},{0xba7d80,number}
};
static u8 *resolve(u32 va){
    if(va==0x1cb969c || va==0x1cd71e8 || va==0x1cd72c0) return (u8*)&active;
    if(va==0x1918818) return dialog;
    for(u32 i=0;i<sizeof(hooks)/sizeof(hooks[0]);i++) if(hooks[i].va==va) return hooks[i].stub;
    return file+va-0x400c00;
}
static u8 *sample(u8 *p){
    for(u32 i=0;i<sizeof(hooks)/sizeof(hooks[0]);i++) if(hooks[i].stub==p) return file+hooks[i].va-0x400c00;
    return p;
}
#define CHECK(test) do{if(!(test) || bad)return __LINE__;}while(0)
EXPORT int exerciseScore(u8 *exe){
    file=exe;bad=0;
    CHECK(scoreSupported());
    /* One changed field offset disables only this optional feature. */
    u8 *field=resolve(0xb7098d);*field^=1;
    int unknown=scoreSupported();*field^=1;
    CHECK(!unknown);
    active=manager;PTR_AT(manager,4)=row;
    PTR_AT(dialog,0)=dialog;PTR_AT(dialog,8)=impl;impl[0x1e8]=1;
    *(u32*)row=2399;row[4]=3;
    visible[0x70]=1;
    playCount=4;highScore=1008334;grade=12;clear=1;chain=1;fc=1;aj=0;
    scoreShow(dialog,row);
    CHECK(!visible[0x70] && value==1008334 && frames[0x3e]==13 && frames[0x45]==1 &&
       frames[0x4c]==2 && frames[0x37]==1 && visible[0x3f] && visible[0x46] && visible[0x4d]);
    scoreHide(dialog);CHECK(visible[0x70]);
    fc=0;aj=1;highScore=1009221;scoreShow(dialog,row);CHECK(frames[0x45]==2);
    highScore=1010000;grade=13;scoreShow(dialog,row);CHECK(frames[0x45]==3 && frames[0x3e]==14);
    playCount=highScore=0;scoreShow(dialog,row);
    CHECK(!value && !frames[0x3e] && !frames[0x45] && !frames[0x4c] && !frames[0x37] &&
       !visible[0x3f] && !visible[0x46] && !visible[0x4d] && !visible[0x38]);
    scoreHide(dialog);CHECK(visible[0x70]);
    row[4]=6;scoreShow(dialog,row);CHECK(visible[0x70]);
    row[4]=3;active=0;scoreShow(dialog,row);CHECK(visible[0x70]);
    return 0;
}
