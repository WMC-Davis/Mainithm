/* Local song picker. Runs on the same selection poll as link invitations,
   but has its own heartbeat and never publishes a room action. */
#pragma once
enum { PHONE_BEAT=51,PHONE_SEQ,PHONE_ID,PHONE_ASK,PHONE_ACK,PHONE_RESULT,
       GAME_BEAT,GAME_SESSION,GAME_TRACK,GAME_LIMIT,GAME_PAGE,GAME_PLAYER,PHONE_PLAYER };
enum { PHONE_OK=1,PHONE_SKIP,PHONE_MISSING,PHONE_BUSY };
static u32 phoneSession,phoneTrack,phoneSampled,phonePlayed,phonePage;
static u32 phoneQuestion,phoneSong,phoneNext;
static unsigned short phoneName[32];
static int phoneLive(u32 t) {
    u32 beat=bus[PHONE_BEAT];
    return beat && t-beat<3000;
}
static u32 phonePending(void) {
    u32 seq=bus[PHONE_SEQ];
    return (int)seq>0 && seq!=bus[PHONE_ACK] ? seq : 0;
}
static void phoneAck(u32 seq,u32 result) {
    if(!seq || seq!=phonePending()) return;
    bus[PHONE_RESULT]=result;
    u32 id=bus[PHONE_ID],ask=bus[PHONE_ASK];
    if(bus[PHONE_SEQ]==seq){
        u32 version=beginSample(PHONE_REV);
        bus[SAMPLE_SEQ]=seq;bus[SAMPLE_ID]=id;bus[SAMPLE_ASK]=ask;
        bus[SAMPLE_RESULT]=result;bus[SAMPLE_STAMP]=GetTickCount();
        bus[PHONE_REV]=version;
    }
    bus[PHONE_ACK]=seq;
}
static void phoneClearName(void) {
    for(int i=0;i<16;i++) bus[1280000+i]=0;
}
static void phoneReset(void) {
    bus[GAME_BEAT]=bus[GAME_PAGE]=bus[GAME_SESSION]=bus[GAME_TRACK]=bus[GAME_LIMIT]=bus[GAME_PLAYER]=0;
    phoneSession=phoneTrack=phoneSampled=phonePlayed=phonePage=0;
    phoneClearName();
}
/* The HUD receives a UTF-8 MSVC string. Do not compare an incomplete name,
   a malformed sequence, or a prefix of an overlong string with a queue entry. */
static u32 phoneDecode(unsigned short *out,const u8 *s,u32 size) {
    u32 k=0;
    if(!s || !size || size>93) return 0;
    for(u32 i=0;i<size;) {
        u32 c=s[i++];
        if(c>=128) {
            if(c<0xc2 || c>0xf4) return 0;
            u32 n=c<0xe0?1:c<0xf0?2:3;
            if(i+n>size) return 0;
            c&=0x3fu>>n;
            for(u32 a=0;a<n;a++) {
                u32 d=s[i++];
                if((d&0xc0)!=0x80) return 0;
                c=(c<<6)|(d&63);
            }
            if((n==2 && c<0x800) || (n==3 && c<0x10000) ||
               (c>=0xd800 && c<=0xdfff) || c>0x10ffff) return 0;
        }
        if(c<32 || c==127 || k>=31) return 0;
        if(c>0xffff) {
            if(k>=30) return 0;
            c-=0x10000;
            out[k++]=(unsigned short)(0xd800+(c>>10));
            c=0xdc00+(c&1023);
        }
        out[k++]=(unsigned short)c;
    }
    return k;
}
/* MATE 2.50. Track label cbc20f increments the b101d0 getter. The credit
   end check b17df0 compares that zero-based value to b113d0(impl). Use
   the same getter, including bonus tracks, instead of assuming three.
   PlayerData c65015 -> b10500 -> b102f0 chooses the visible player name
   at +2868, with the +2880 override when nonempty. No card/account ID. */
static int phoneSupported(u8 *base) {
    return WORD_AT(base,0x8bc20f)==0x7957c9e8 && WORD_AT(base,0x7101d3)==0xc320408b &&
           WORD_AT(base,0x717dff)==0xbf204e8b && WORD_AT(base,0x7113d0)==0x5308ec83 &&
           WORD_AT(base,0x7114c8)==0x000009b8 && WORD_AT(base,0x865015)==0x7b160ce8 &&
           WORD_AT(base,0x71031f)==0x28688f8d && WORD_AT(base,0x71036d)==0x2890bf83 &&
           WORD_AT(base,0x7188a3)==0x002c7883 && WORD_AT(base,0x711490)==0x25c4888b;
}
#ifdef TEST_HOST
static u32 mockLimit;
static u8 mockName[94],mockImpl[0x2898];
EXPORT int verifyPhone(u8 *base){return phoneSupported(base);}
EXPORT void phoneTest(u32 track,u32 limit,u8 *name,u32 size) {
    WORD_AT(mockImpl,0x20)=track-1;mockLimit=limit;
    /* Exercise the same inline, override and long-string paths as the HUD. */
    size=name && size<sizeof(mockName)?size:0;
    WORD_AT(mockImpl,0x2890)=0;
    u8 *s=mockImpl+(size<16?0x2868:0x2880);
    WORD_AT(s,16)=size;WORD_AT(s,20)=size<16?15:sizeof(mockName)-1;
    if(size>=16) PTR_AT(s,0)=mockName;
    for(u32 i=0;i<size;i++) (size<16?s:mockName)[i]=name[i];
    phoneSampled=0;
}
#endif
static int phoneProfile(u8 *manager,u32 *track,u32 *limit,unsigned short *out) {
#ifdef TEST_HOST
    (void)manager;
    u8 *impl=mockImpl;
    *limit=mockLimit;
#else
    typedef u32 (THIS *TrackLimit)(void *);
    if(!manager || !PTR_AT(manager,4) || !phoneSupported(baseExe) ||
       !PTR_AT(AT(0x1ca0c88),0) || !PTR_AT(AT(0x1cb9698),0)) return 0;
    u8 *impl=PTR_AT(manager,4);
    if(WORD_AT(impl,0x2c)!=0) return 0; /* Not ordinary music selection. */
    *limit=((TrackLimit)AT(0xb113d0))(impl);
#endif
    *track=WORD_AT(impl,0x20)+1;
    if(!*track || *track>*limit || *limit>9) return 0;
    u8 *s=impl+(WORD_AT(impl,0x2890)?0x2880:0x2868);
    u32 size=WORD_AT(s,16);
    u32 cap=WORD_AT(s,20);
    const u8 *text=cap<16?s:PTR_AT(s,0);
    if(size>cap || cap<15 || cap>65535) size=0;
    out[phoneDecode(out,text,size)]=0;
    return 1;
}
static void phonePlay(u32 t) {
    if(!phoneLive(t)) {
        if(phoneSession || phonePlayed) phoneReset();
        return;
    }
    if(!phonePlayed) phoneClearName();
    phonePlayed=1;
    phonePage=bus[GAME_PAGE]=2;bus[GAME_BEAT]=t;
    phoneAck(phonePending(),PHONE_BUSY);
}
static void phoneSample(u8 *manager,u32 page,u32 t) {
    if(phoneSampled && t-phoneSampled<200 && phonePage==page) return;
    unsigned short name[32];
    u32 track=0,limit=0;
    if(!phoneProfile(manager,&track,&limit,name)) {
        phoneReset();
        bus[GAME_BEAT]=t;phoneSampled=t;phonePage=page;
        return;
    }
    int changed=0;
    for(u32 i=0;i<32;i++) {
        if(name[i]!=phoneName[i]) {changed=1;break;}
        if(!name[i]) break;
    }
    /* Play -> track 1 also distinguishes consecutive single-track credits
       for the same player. Reopening the menu alone never consumes a turn. */
    if(!phoneSession || changed || track<phoneTrack || (track==1 && phonePlayed)) {
        if(!phoneNext) phoneNext=t&0x7fffffff;
        phoneSession=phoneNext=phoneNext==0x7fffffff?1:phoneNext+1;
        bus[GAME_PAGE]=0;
        phoneClearName();
    }
    volatile unsigned short *player=(volatile unsigned short *)(bus+1280000);
    if(changed || phonePlayed || !phoneSampled || player[0]!=name[0]) {
        /* A concurrent reader must never see a matching shorter prefix. */
        u32 n=0;
        while(n<31 && name[n]) n++;
        do {player[n]=phoneName[n]=name[n];} while(n--);
    }
    phonePlayed=0;phoneSampled=t;
    bus[GAME_PLAYER]=0;bus[GAME_SESSION]=phoneSession;
    bus[GAME_TRACK]=phoneTrack=track;bus[GAME_LIMIT]=limit;
    bus[GAME_PAGE]=phonePage=page;bus[GAME_BEAT]=t;
}
static void phoneDismiss(u8 *music) {
    if(phoneQuestion){promptClose(music);surface(0,0,0);}
    phoneQuestion=phoneSong=0;
}
static int phoneBlocked(u32 t) {
    return asking || (bus[STAGE] && t-bus[BEAT]<1500 && (bus[ROOM] || bus[ARM]));
}
/* Return true only when the original button should be consumed. */
static int phonePoll(u8 *m,u8 *manager,int key,u32 t,int browsing) {
    u32 seq=phonePending(),song=bus[PHONE_ID],ask=bus[PHONE_ASK];
    int active=phoneLive(t),wasOpen=phoneQuestion!=0;
    if(!active) {
        if(wasOpen) phoneDismiss(m);
        if(phoneSession || phoneSampled) phoneReset();
        return wasOpen;
    }
    u32 previous=phoneSession,track=phoneTrack;
    phoneSample(manager,browsing?1:3,t);
    if(!seq && !wasOpen) return 0;
    if(wasOpen && seq!=phoneQuestion) {
        /* A replacement has its own ticket. Discard the old button event,
           then process the new ticket on a fresh idle frame. */
        phoneDismiss(m);
        return 1;
    }
    if(!browsing || !phoneSession || previous!=phoneSession || track!=phoneTrack ||
       phoneBlocked(t) || bus[PHONE_PLAYER] || ask>2 || !song || song>=1000000 ||
       (wasOpen && (song!=phoneSong || !ask))) {
        if(wasOpen) phoneDismiss(m);
        phoneAck(seq,PHONE_BUSY);
        return wasOpen;
    }
    if(wasOpen) {
        surface(ask==2?16:17,0,song);show(0,WORD_AT(m,0x564),m[0x56a],t);
        promptKey=key;
        int choice=promptPoll(m,seq,t);
        if(!choice) return 1;
        phoneDismiss(m);
        if(choice!=1) {
            if(choice==2) cue(0x44);
            phoneAck(seq,choice==2?PHONE_SKIP:PHONE_BUSY);
            return 1;
        }
    } else if(key!=-1) return 0; /* Never redirect an in-flight local press. */
    u32 g,i;
    if(!locate(m,song,&g,&i)) {phoneAck(seq,PHONE_MISSING);return wasOpen;}
    u32 folder=WORD_AT(PTR_AT(m,0xb48),4*g);
    u8 *row=PTR_AT(PTR_AT(m,0xb3c)+44*folder+32,0)+284*i;
    if(!playable(row)) {phoneAck(seq,PHONE_MISSING);return wasOpen;}
    if(phonePending()!=seq || bus[PHONE_ID]!=song || phoneBlocked(t)) {
        phoneAck(seq,PHONE_BUSY);return wasOpen;
    }
    if(ask && !wasOpen) {
        u8 before=row[4];
        if(ask==1 && bus[PHONE_MASTER] && before<5)row[4]=3;
        if(!promptOpen(m,row,seq,t)){row[4]=before;phoneAck(seq,PHONE_BUSY);return 0;}
        phoneQuestion=seq;phoneSong=song;
        scoreShow(promptDialog,row);row[4]=before;
        surface(ask==2?16:17,0,song);show(0,WORD_AT(m,0x564),m[0x56a],t);cue(0x10c);
        return 1;
    }
    u32 oldG=WORD_AT(m,0xec),oldI=WORD_AT(m,0xf0);
    /* A regular queue pick prefers MASTER only when the local chart
       exists. Deploy copies the entry. Restore the original folder row. */
    u8 previousChart=row[4];
    if(ask!=2 && bus[PHONE_MASTER] && previousChart<5)row[4]=3;
    refresh(m,g,i,manager);
    row[4]=previousChart;
    if(WORD_AT(m,0x564)!=song) {
        if(validRow(m,oldG,oldI)) refresh(m,oldG,oldI,manager);
        phoneAck(seq,PHONE_MISSING);
    } else {
        tab=0;lastObj=0;surface(0,0,0);
        show(0,song,m[0x56a],t);
        cue(0x48);phoneAck(seq,PHONE_OK);
    }
    return 1;
}
