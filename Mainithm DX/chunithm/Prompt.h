/* MATE 2.50: the game's MusicConfirmDialog and SelectYesNo strip.
   Keep the ordinary music selection state. Only that screen's own dialog
   can pass its "dialog closed" test while our invitation is displayed. */
#pragma once
API int FlushInstructionCache(Handle,const void*,u32);
enum { PROMPT_YES=21,PROMPT_NO=22,PROMPT_GROUP=22,PROMPT_SET=32,
       PROMPT_CANCEL=27,PROMPT_CANCEL_GROUP=27,PROMPT_CANCEL_SET=23 };
/* The menu has a second layout pass before the existing input read.
   MATE otherwise reinstates its own command set, including a disabled
   left arrow at slot zero, before it can poll our controls. */
static void THIS menuLayout(u8 *m);
static u8 *promptSite,*promptMusic,*promptDialog,*layoutSite;
static u32 promptSaved,promptTag,promptSince,layoutSaved;
static int promptKey;
typedef struct {u8 *owner,*view;u32 previous;} PromptBar;
static PromptBar promptBars[2];

static int __attribute__((used,noinline)) promptGateOwner(u8 *dialog,u8 *music){
    if(promptTag && music==promptMusic && dialog==promptDialog &&
       PTR_AT(dialog,0)==AT(0x1918818) && PTR_AT(dialog,8) &&
       PTR_AT(dialog,8)[0x1e8]) return 1;
    return ((Allowed)AT(0xc882b0))(dialog);
}
static __attribute__((naked)) void promptGate(void){
    __asm__("pushl %edi\n pushl %ecx\n call _promptGateOwner\n addl $8,%esp\n ret");
}
static u32 promptDelta(void){return (u32)promptGate-(u32)(promptSite+5);}
static u32 layoutDelta(void){return (u32)menuLayout-(u32)(layoutSite+5);}
static int promptChange(u8 *site,u32 from,u32 to){
    u32 old,discard;
    if(!site || site[0]!=0xe8 || WORD_AT(site,1)!=from ||
       !VirtualProtect(site,5,0x40,&old)) return 0;
    WORD_AT(site,1)=to;
    FlushInstructionCache((Handle)-1,site,5);
    VirtualProtect(site,5,old,&discard);
    return 1;
}
static inline int promptInstall(u8 *base){
    if(!base || promptSite || layoutSite) return 0;
    u8 *site=base+0x8bd69d,*entry=base+0x68002;
    if(site[0]!=0xe8 || site+5+(int)WORD_AT(site,1)!=entry ||
       *entry!=0xe9 || entry+5+(int)WORD_AT(entry,1)!=base+0x8882b0 ||
       WORD_AT(site,5)!=0x840fc084 || WORD_AT(base,0x72e0b0)!=0x8b08518b ||
       WORD_AT(base,0x8882b0)!=0x8bf18b56 || WORD_AT(base,0x888360)!=0x8bf18b56 ||
       WORD_AT(base,0x888190)!=0x8bf18b56 || WORD_AT(base,0x888880)!=0x8bf18b56 ||
       WORD_AT(base,0x888550)!=0x24ac8d55 || WORD_AT(base,0x8b67c0)!=0xe908498b ||
       WORD_AT(base,0x8b6640)!=0x6aec8b55 || WORD_AT(base,0x8c3a50)!=0x5328ec83 ||
       WORD_AT(base,0x8ce8b0)!=0x5628ec83) return 0;
    promptSite=site;
    promptSaved=WORD_AT(site,1);
    if(!promptChange(promptSite,promptSaved,promptDelta())){
        promptSite=0;
        return 0;
    }
    /* A mismatched submenu must not disable the separate music invitation. */
    site=base+0x8cbd38;entry=base+0x5329c;
    if(site[0]==0xe8 && site+5+(int)WORD_AT(site,1)==entry && *entry==0xe9 &&
       entry+5+(int)WORD_AT(entry,1)==base+0x8cf6d0 &&
       WORD_AT(site,5)==0x0124be80 && WORD_AT(base,0x8cf6d0)==0x8d08ec83 &&
       WORD_AT(base,0x8b32e0)==0x8b565553 && WORD_AT(base,0x8b33e0)==0xe908498b){
        layoutSite=site;
        layoutSaved=WORD_AT(site,1);
        if(!promptChange(site,layoutSaved,layoutDelta())) layoutSite=0;
    }
    return 1;
}
static inline void promptRemove(void){
    /* No UI calls from DllMain. promptClose runs on the game thread. */
    if(layoutSite && promptChange(layoutSite,layoutDelta(),layoutSaved)) layoutSite=0;
    if(promptSite && promptChange(promptSite,promptDelta(),promptSaved)) promptSite=0;
    promptTag=0;
    promptMusic=promptDialog=0;
    promptBars[0].owner=promptBars[1].owner=0;
}
#ifdef TEST_HOST
static int testUnavailable;
EXPORT void promptUnavailable(int fail){testUnavailable=fail;}
EXPORT int verifyPrompt(u8 *base){
    if(!promptInstall(base)) return 0;
    int layout=layoutSite!=0;
    promptRemove();
    return layout && !promptSite && !layoutSite;
}
#else
typedef u8 *(THIS *PromptFind)(void*,u32);
typedef void (THIS *PromptShow)(void*,u8*);
static u8 *promptFind(void){
    u8 *manager=PTR_AT(AT(0x1cb96a0),0);
    if(!manager || !PTR_AT(manager,8)) return 0;
    u8 *dialog=((PromptFind)AT(0xb2e0b0))(manager,WORD_AT(AT(0x1c20128),0));
    return dialog && PTR_AT(dialog,0)==AT(0x1918818) && PTR_AT(dialog,8) ? dialog:0;
}
static u8 *promptButtons(u8 *view){
    if(!view || !PTR_AT(view,8)) return 0;
    u8 *buttons=PTR_AT(PTR_AT(view,8),8);
    return buttons && PTR_AT(buttons,0)==AT(0x190f75c) ? PTR_AT(buttons,8):0;
}
static void promptSet(u8 *m,int group,int menu){
    ((SelectMenu)AT(0xcb67c0))(PTR_AT(m,0x68),&group);
    /* Refresh permitted actions for the current page, as the game does
       when switching between the selection and confirmation strips. */
    if(menu) ((Drain)AT(0xcce8b0))(m);
    else ((Drain)AT(0xcc3a50))(m);
}
#endif
/* MenuButtonSetTableRecord 32 = actions 21/22 on columns 0..7/8..15.
   Set 23 = action 27 on all 16 columns. Remember the previous group,
   not the set number. They are separate indices on MATE. */
static int promptBar(u8 *m,int menu,int on){
    PromptBar *bar=&promptBars[menu];
#ifdef TEST_HOST
    bar->owner=on?m:0;
    return !on || m!=0;
#else
    if(!promptSite || !m || (menu && !layoutSite)){
        bar->owner=0;
        return !on;
    }
    u8 *view=PTR_AT(m,0x68),*buttons=promptButtons(view);
    u32 group=menu?PROMPT_CANCEL_GROUP:PROMPT_GROUP;
    u32 set=menu?PROMPT_CANCEL_SET:PROMPT_SET;
    if(!buttons || m!=bar->owner || view!=bar->view) bar->owner=0;
    if(!buttons) return 0;
    u8 *impl=PTR_AT(view,8);
    u32 current=WORD_AT(impl,0x198);
    if(bar->owner && current!=group) bar->owner=0;
    if(!on){
        if(bar->owner) promptSet(m,(int)bar->previous,menu);
        bar->owner=0;
        return 1;
    }
    if(!bar->owner){
        if(current>=29 || current==group) return 0;
        bar->owner=m;
        bar->view=view;
        bar->previous=current;
        promptSet(m,(int)group,menu);
    }
    if(WORD_AT(impl,0x198)==group && WORD_AT(buttons,0x1a0)==set) return 1;
    if(WORD_AT(impl,0x198)==group) promptSet(m,(int)bar->previous,menu);
    bar->owner=0;
    return 0;
#endif
}
static inline int promptChoiceBar(u8 *m,int on){return promptBar(m,0,on);}
static inline int promptCancelBar(u8 *m,int on){return promptBar(m,1,on);}
static inline void promptClose(u8 *m){
    if(!promptTag) return;
#ifndef TEST_HOST
    /* Resolve objects afresh: a saved pointer may belong to the last credit. */
    u8 *dialog=promptFind();
    if(dialog && dialog==promptDialog && PTR_AT(dialog,8)[0x1e8])
    {
        scoreHide(dialog);
        ((Drain)AT(0xc88190))(dialog);
    }
#endif
    promptChoiceBar(m,0);
    promptDialog=promptMusic=0;
    promptTag=0;
}
static inline int promptOpen(u8 *m,u8 *row,u32 tag,u32 t){
    if(!m || !row || !tag || promptTag || !WORD_AT(row,0)) return 0;
#ifndef TEST_HOST
    if(!promptSite || !playable(row)) return 0;
    u8 *view=PTR_AT(m,0x68);
    if(!promptButtons(view)) return 0;
    u32 previous=WORD_AT(PTR_AT(view,8),0x198);
    if(previous>=29 || previous==PROMPT_GROUP) return 0;
    u8 *dialog=promptFind();
    if(!dialog || !((Allowed)AT(0xc882b0))(dialog)) return 0;
    /* Stock show(row) copies a 284-byte local music entry, including the
       jacket information. Don't enter the game's special-song handler. */
    ((PromptShow)AT(0xc88880))(dialog,row);
    if(!PTR_AT(dialog,8)[0x1e8]) return 0;
    promptDialog=dialog;
#else
    if(testUnavailable) return 0;
    promptDialog=m;
#endif
    promptMusic=m;
    promptTag=tag;
    promptSince=t;
    if(!promptChoiceBar(m,1)){
        promptClose(m);
        return 0;
    }
    return 1;
}
static inline int promptPoll(u8 *m,u32 tag,u32 t){
    if(!tag || tag!=promptTag || m!=promptMusic) return -1;
#ifndef TEST_HOST
    u8 *dialog=promptFind(),*view=PTR_AT(m,0x68),*buttons=promptButtons(view);
    if(!dialog || dialog!=promptDialog || !PTR_AT(dialog,8)[0x1e8] ||
       view!=promptBars[0].view || promptBars[0].owner!=m ||
       !buttons || WORD_AT(PTR_AT(view,8),0x198)!=PROMPT_GROUP ||
       WORD_AT(buttons,0x1a0)!=PROMPT_SET) return -1;
    if(!((Allowed)AT(0xc88360))(dialog)) return t-promptSince<2500 ? 0:-1;
#else
    (void)t;
#endif
    return promptKey==PROMPT_YES ? 1 : promptKey==PROMPT_NO ? 2 : 0;
}

