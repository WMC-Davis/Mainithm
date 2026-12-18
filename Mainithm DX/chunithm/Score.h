/* MATE 2.50. MusicConfirmDialog reuses the select music box. Its C_branch
   image covers just the result line. Populate the underlying original casts
   like the stock carousel, then hide the cover only during our invitation.
   No user identifier or play data enters shared memory. */
#pragma once

/* Check entry, result-field and callee-cleanup instructions. None are
   relocated addresses. An unsupported layout keeps the original cover. */
static inline int scoreSupported(void){
    return WORD_AT(AT(0xc8874e),0)==0x01007068 && WORD_AT(AT(0xcb70d5),0)==0x01002568 &&
           WORD_AT(AT(0xb70050),0)==0x0424448b && WORD_AT(AT(0xb7008d),0)==0x0cc1448b &&
           WORD_AT(AT(0xb70950),0)==0x0424448b && WORD_AT(AT(0xb7098d),0)==0x08c1448b &&
           WORD_AT(AT(0xb70ac0),0)==0x0824448b && WORD_AT(AT(0xb70b20),0)==0xcc0008c2 &&
           WORD_AT(AT(0xb70b60),0)==0x0424448b && WORD_AT(AT(0xb70ba0),0)==0x20c1448a &&
           WORD_AT(AT(0xb71760),0)==0x0424448b && WORD_AT(AT(0xb7179f),0)==0x01217980 &&
           WORD_AT(AT(0xb71270),0)==0x0424448b && WORD_AT(AT(0xb712b6),0)==0x28c27c80 &&
           WORD_AT(AT(0xb70fc0),0)==0x0424448b && WORD_AT(AT(0xb71006),0)==0x0cc27c81 &&
           WORD_AT(AT(0xb6ffe0),0)==0x0424448b && WORD_AT(AT(0xb7001d),0)==0x24c1448b &&
           WORD_AT(AT(0x10b8536),0)==0x2b20418b && WORD_AT(AT(0x10a20d8),0)==0xb81c482b &&
           WORD_AT(AT(0xba7d80),0)==0x6aec8b55 && WORD_AT(AT(0xba7e08),0)==0xcc0018c2 &&
           WORD_AT(AT(0xba7860),0)==0x6aec8b55 && WORD_AT(AT(0xba78d8),0)==0xcc0010c2 &&
           WORD_AT(AT(0xba7a40),0)==0x6aec8b55 && WORD_AT(AT(0xba7ab4),0)==0xcc000cc2;
}

#ifndef TEST_HOST
typedef u32 (THIS *ScoreValue)(void*,const u8*);
typedef u8 (THIS *ScoreFlag)(void*,const u8*);
typedef u32 *(THIS *ScoreGrade)(void*,u32*,const u8*);
typedef void (THIS *ScoreNumber)(void*,u32,u32,u32,double,u32);
typedef void (THIS *ScorePattern)(void*,u32,u32,u32,u32);
typedef void (THIS *ScoreVisibility)(void*,u32,u32,u32);
typedef u32 (*ScoreCount)(void);
enum { SCORE_BOX=0x1010008, SCORE_MASK=0x2010070, SCORE_DIGITS=0x2010025 };
static u8 *scoreDialog;

static inline void scoreBadge(u8 *ui,u32 cast,u32 index,int effect){
    ((ScorePattern)AT(0xba7860))(ui,SCORE_BOX,cast,index,0);
    ((ScoreVisibility)AT(0xba7a40))(ui,SCORE_BOX,cast+1,effect!=0);
}
static inline void scoreShow(u8 *dialog,u8 *row){
    scoreDialog=0;
    if(!dialog || !row || !WORD_AT(row,0) || PTR_AT(dialog,0)!=AT(0x1918818) ||
       !PTR_AT(dialog,8) || !PTR_AT(dialog,8)[0x1e8] || !scoreSupported()) return;
    u8 *manager=PTR_AT(AT(0x1cb969c),0);
    if(!manager || !PTR_AT(manager,4) || !PTR_AT(AT(0x1cd71e8),0) ||
       !PTR_AT(AT(0x1cd72c0),0)) return;

    /* Use the invite row's chart, not the song currently behind the dialog.
       The game's own rank lookup also handles revisions to grade thresholds. */
    u8 chart=row[4];
    u32 ranks=((ScoreCount)AT(0x10b8530))();
    if(chart>=6 || chart>=((ScoreCount)AT(0x10a20d0))() || !ranks || ranks>14) return;
    u32 points=((ScoreValue)AT(0xb70050))(row,&chart);
    u32 plays=((ScoreValue)AT(0xb70950))(row,&chart);
    u32 clear=0,rank=0,combo=0,chain=0;
    if(points>1010000 || (!plays && points)) return;
    if(plays){
        u32 grade=0;
        ((ScoreGrade)AT(0xb70ac0))(row,&grade,&chart);
        if(grade>=ranks) return;
        rank=grade+1;
        u8 lamp=((ScoreFlag)AT(0xb70b60))(row,&chart);
        if(lamp) clear=lamp+1;
        if(((ScoreFlag)AT(0xb71760))(row,&chart)) combo=1;
        if(((ScoreFlag)AT(0xb71270))(row,&chart)) combo=2;
        if(((ScoreFlag)AT(0xb70fc0))(row,&chart)) combo=3;
        chain=((ScoreValue)AT(0xb6ffe0))(row,&chart);
        if(clear>7 || chain>2) return;
    }
    u8 *ui=PTR_AT(dialog,8)+0x68;
    ((ScoreNumber)AT(0xba7d80))(ui,SCORE_BOX,SCORE_DIGITS,points,0.,0);
    scoreBadge(ui,0x201004c,clear,clear!=0);
    scoreBadge(ui,0x201003e,rank,rank>=9);
    scoreBadge(ui,0x2010045,combo,combo!=0);
    scoreBadge(ui,0x2010037,chain,chain!=0);
    ((ScoreVisibility)AT(0xba7a40))(ui,SCORE_BOX,SCORE_MASK,0);
    scoreDialog=dialog;
}
static inline void scoreHide(u8 *dialog){
    if(dialog && dialog==scoreDialog && PTR_AT(dialog,0)==AT(0x1918818) && PTR_AT(dialog,8))
        ((ScoreVisibility)AT(0xba7a40))(PTR_AT(dialog,8)+0x68,SCORE_BOX,SCORE_MASK,1);
    scoreDialog=0;
}
#else
static inline void scoreShow(u8 *dialog,u8 *row){(void)dialog;(void)row;}
#endif
