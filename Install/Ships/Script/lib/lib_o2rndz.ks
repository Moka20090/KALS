@LAZYGLOBAL OFF.
// lib_o2rndz.ks -- ORBIT TGT 2021/034/ (after the real SPEC 34): the RENDEZVOUS, from the orbit OMS-2 left to a point beside another vessel, where
// PROX OPS (STKP) takes over. The page picks the target, shows where it is, plans the burns and hands them to MNVR EXEC one by one.
//   THE PLAN is KalsCoproc's (coproc/Rndz.cs, ADDONS:KALS:RNDZSOLVE, on its own thread): both vehicles coasted n-body (J2, the Moon, the Sun), the Shuttle's own burns:
//     NC phasing, NPC plane change, NH height, NCC a correction, NSR onto the target's orbit 3.7 km behind it or more, TI the transfer, MC the midcourse
//     corrections, BRK the braking at T2, at the OFFSET from the target (its LVLH: X ahead, Y right, Z down; default 150 m behind).
//   THE LEG = what is still to fly: PHASE (NC NPC NH ...), NSR, TI, MC, BRK. It moves on by itself as MNVR EXEC flies the burns (o2zFlown), and the rest of
//     the plan is solved again from the orbit the burn really left: every burn corrects the one before it, as the ground did for each.
//   LOAD puts the whole plan into the flight-plan tree (a branch of our burns) and its next burn into MNVR EXEC: over 4 m/s on the OMS (PEG 8 aims at the next
//     burn's ignition), the small ones on the RCS (lib_o2rcsb.ks). Nothing burns without ARM and EXEC.
//   NEXT AUTO does that LOAD by itself after each cutoff, once the rest is solved again: the tree and MNVR EXEC always hold the newest plan. MAN: the crew's.
//   ANOTHER TARGET than the plan's (picked on the map or here) drops nothing by itself: the page asks, NEW TGT or KEEP TGT (o2zTgtChk).
//   THE VIEW: far away the target's orbit (dashed) with the target on it; inside O2Z_NEAR the relative motion, the target in the middle, V-BAR to the right,
//     R-BAR (the Earth) down, the way in dashed.
// Kept on the vessel's volume (1:/o2q_rndz.json): a re-RUN of ops2q goes on with the same leg and times.
// Needs ops2q.ks's functions and globals; called from its loop only. The field ids start with "z".
GLOBAL O2Z_FILE IS "1:/o2q_rndz.json".
GLOBAL O2Z_LEGS IS LIST("PHASE", "NSR", "TI", "MC", "BRK").
GLOBAL O2Z_LEAD IS LIST(600, 300, 300, 120, 60).    // s from SOLVE to the first burn, by leg: time to LOAD, ARM, EXEC (and to turn, with the OMS)
GLOBAL O2Z_TRL IS 3700.                      // m behind the target at NSR (2 NM), further when the pass by it before NSR is under O2Z_PASS (the solver's Trail)
GLOBAL O2Z_PASS IS 1000.                     // m: a pass nearer than this is said
GLOBAL O2Z_NEAR IS 40000.                    // m: nearer than this the view is the relative motion
GLOBAL O2Z_AGAIN IS 20.                      // s after a cutoff: the rest is solved again
GLOBAL O2Z_STK IS 200.                       // m: PROX OPS takes over inside this
GLOBAL O2Z_MINOFF IS 50.                     // m: the T2 point is never nearer to the target
GLOBAL o2zS IS LEXICON("tgt", "", "id", "", "leg", 0, "t3", 0, "t4", 0, "t2", 0, "trl", 0, "nms", LIST(), "pend", LIST(0, 0, 0, 0)).   // the target's name and id, the leg (5 = done), the times of NSR /
                                             // TI / T2 and the m behind the target at NSR, kept once a burn of the plan is flown (UT; 0 = open), the loaded plan's burns and these four of it
GLOBAL o2zP IS LEXICON().                    // the last SOLVE (RNDZSOLVE's RESULT + "leg"), empty = none for what the page shows
GLOBAL o2zNav IS LEXICON("ok", FALSE, "why", "NO TARGET").   // RNDZNAV
GLOBAL o2zH IS 0.                            // the running solve's handle
GLOBAL o2zOn IS FALSE.
GLOBAL o2zOnLeg IS 0.
GLOBAL o2zAuto IS 0.                         // UT of the next solve by itself, 0 = none
GLOBAL o2zOnA IS FALSE.                      // the running solve is that one
GLOBAL o2zLd IS FALSE.                       // NEXT AUTO: its plan waits to be loaded
GLOBAL o2zAsk IS FALSE.                      // the target now is not the plan's: NEW TGT or KEEP TGT
GLOBAL o2zCkT IS -1E9.                       // real time of the last look at the target off the page
GLOBAL o2zV IS LIST().                       // the vessels the list offers, and their words
GLOBAL o2zW IS LIST().
GLOBAL o2zVT IS -1E9.                        // real time of the last scan
GLOBAL o2zDv IS 0.                           // m/s in the OMS tanks at the last scan
GLOBAL o2zTr IS LIST().                      // our track in the target's LVLH: LIST(x, z) m, newest last
GLOBAL o2zTrT IS -1E9.

FUNCTION o2zHas { RETURN o2qFbwHas("RNDZNAV") AND o2qFbwHas("RNDZSOLVE"). }
FUNCTION o2zDefs {
    o2Def("ztgt", "C", -1).
    o2Def("zleg", "C", 0).
    o2Def("zrev", "N", 0, 1, 0, 30, 1, 10, 0).          // whole revolutions to NSR, 0 = AUTO
    o2Def("zox", "N", -150, 10, -99999, 99999, 1, 1000, 0).   // m, the target's LVLH
    o2Def("zoy", "N", 0, 10, -9999, 9999, 1, 1000, 0).
    o2Def("zoz", "N", 0, 10, -9999, 9999, 1, 1000, 0).
    o2Def("znext", "C", 0).                             // NEXT: MAN / AUTO
}
FUNCTION o2zSave {
    WRITEJSON(LEXICON("tgt", o2zS["tgt"], "id", o2zS["id"], "leg", o2zS["leg"], "t3", o2zS["t3"], "t4", o2zS["t4"], "t2", o2zS["t2"], "trl", o2zS["trl"], "nms", o2zS["nms"], "pend", o2zS["pend"],
        "rev", o2Val["zrev"], "ox", o2Val["zox"], "oy", o2Val["zoy"], "oz", o2Val["zoz"], "next", o2Val["znext"]), O2Z_FILE).
}
FUNCTION o2zInit {                           // at RUN: the leg and the times back, and the target when none is selected
    o2zDefs().
    IF NOT EXISTS(O2Z_FILE) OR NOT o2zHas() { RETURN. }
    LOCAL d IS READJSON(O2Z_FILE).
    IF NOT d:ISTYPE("Lexicon") OR NOT d:HASKEY("id") { RETURN. }
    IF d["tgt"] = "" { RETURN. }
    SET o2Val["zrev"] TO d["rev"]. SET o2Val["zox"] TO d["ox"]. SET o2Val["zoy"] TO d["oy"]. SET o2Val["zoz"] TO d["oz"]. SET o2Val["znext"] TO d["next"].
    SET o2zS TO LEXICON("tgt", d["tgt"], "id", d["id"], "leg", d["leg"], "t3", d["t3"], "t4", d["t4"], "t2", d["t2"], "trl", d["trl"], "nms", d["nms"], "pend", d["pend"]).
    SET o2Val["zleg"] TO MIN(4, d["leg"]).
    IF NOT HASTARGET { o2zBack(). }          // another one is selected: the page asks (o2zTgtChk)
    o2qLogLine("RNDZ: " + d["tgt"] + " again, leg " + (CHOOSE O2Z_LEGS[d["leg"]] IF d["leg"] < 5 ELSE "DONE")).
}

// ---- the target
FUNCTION o2zGetNav {
    IF NOT o2zHas() { SET o2zNav TO LEXICON("ok", FALSE, "why", "OLDER DLL (NO RNDZNAV)"). RETURN. }
    SET o2zNav TO ADDONS:KALS:RNDZNAV.
}
FUNCTION o2zHeld {                           // a rendezvous is under way: another target would lose something
    IF o2qLoaded() AND o2qLoad["tag"] = "RNDZ" { RETURN TRUE. }
    RETURN o2zS["leg"] < 5 AND (o2zS["leg"] > 0 OR o2zS["nms"]:LENGTH > 0).
}
FUNCTION o2zTgtChk {                         // o2zNav's target against the plan's (by the vessel's id: two may have the same name)
    LOCAL was IS o2zAsk.
    SET o2zAsk TO FALSE.
    IF NOT o2zNav["ok"] { RETURN. }
    IF o2zNav["id"] = o2zS["id"] { SET o2zS["tgt"] TO o2zNav["name"]. RETURN. }
    IF NOT o2zHeld() { o2zNew(). RETURN. }
    SET o2zAsk TO TRUE.
    IF NOT was { o2zTr:CLEAR(). o2qSay("TARGET IS " + o2zNm(o2zNav["name"], 16) + ", THE PLAN'S IS " + o2zNm(o2zS["tgt"], 16) + ": SEE ORBIT TGT", "Y"). }
}
FUNCTION o2zBack {                           // the plan's target selected again: TRUE when it is there
    LOCAL all IS LIST().
    LIST TARGETS IN all.
    FOR vq IN all {
        IF vq:NAME = o2zS["tgt"] {
            SET TARGET TO vq.
            WAIT 0.
            o2zGetNav().
            IF o2zNav["ok"] AND o2zNav["id"] = o2zS["id"] { RETURN TRUE. }
        }
    }
    RETURN FALSE.
}
FUNCTION o2zTreeDel {                        // the plan's burns out of the flight-plan tree
    FROM { LOCAL i IS 1. } UNTIL i >= o2flN:LENGTH STEP { SET i TO i + 1. } DO { IF o2flLive(i) AND o2flN[i]["key"]:STARTSWITH("RZ") { o2flDel(i). } }
}
FUNCTION o2zNew {                            // the target now is the new one: nothing of the old plan holds, its burns go out of the tree and MNVR EXEC
    IF o2zOn { o2zH:CANCEL(). SET o2zOn TO FALSE. }
    IF o2zS["nms"]:LENGTH > 0 { o2zTreeDel(). o2qFpPersist(). }
    IF o2qLoaded() AND o2qLoad["tag"] = "RNDZ" { o2qUnld(). }
    SET o2zAsk TO FALSE.
    SET o2zLd TO FALSE.
    SET o2zS TO LEXICON("tgt", o2zNav["name"], "id", o2zNav["id"], "leg", 0, "t3", 0, "t4", 0, "t2", 0, "trl", 0, "nms", LIST(), "pend", LIST(0, 0, 0, 0)).
    SET o2zP TO LEXICON().
    SET o2Val["zleg"] TO 0.
    SET o2zAuto TO 0.
    o2zTr:CLEAR().
    o2zSave().
}
FUNCTION o2zScan {                           // the vessels in orbit about this body, nearest first (debris only while it is the target)
    PARAMETER now IS FALSE.
    IF NOT now AND (uiRt() - o2zVT < 5 OR o2DdOn) { RETURN. }
    SET o2zVT TO uiRt().
    LOCAL skip IS LIST("Debris", "Flag", "EVA", "SpaceObject", "Unknown", "DeployedScienceController", "DeployedSciencePart", "DeployedGroundPart", "DroppedPart").
    LOCAL cur IS CHOOSE o2zNav["name"] IF o2zNav["ok"] ELSE "".
    LOCAL all IS LIST().
    LIST TARGETS IN all.
    LOCAL ds IS LIST().
    SET o2zV TO LIST().
    FOR vq IN all {
        IF vq:BODY:NAME = SHIP:BODY:NAME AND vq:STATUS = "ORBITING" AND (NOT skip:CONTAINS(vq:TYPE) OR vq:NAME = cur) {
            LOCAL d IS vq:DISTANCE.
            LOCAL k IS 0.
            UNTIL k >= ds:LENGTH OR ds[k] > d { SET k TO k + 1. }
            ds:INSERT(k, d).
            o2zV:INSERT(k, vq).
        }
    }
    SET o2zW TO LIST().
    FROM { LOCAL i IS 0. } UNTIL i >= o2zV:LENGTH STEP { SET i TO i + 1. } DO {
        o2zW:ADD(o2zNm(o2zV[i]:NAME, 24):PADRIGHT(25) + (CHOOSE o2F(ds[i] / 1000, 6, 0) IF ds[i] >= 10000 ELSE o2F(ds[i] / 1000, 6, 2)) + " km").
    }
    SET o2zDv TO omsDvOnBoard(o2qThrust()[1]).
}
FUNCTION o2zNm { PARAMETER s, n. LOCAL t IS s:TOUPPER. RETURN CHOOSE t IF t:LENGTH <= n ELSE t:SUBSTRING(0, n). }

FUNCTION o2zSet {                            // a page value changed (o2qSetVal)
    PARAMETER id.
    IF id = "ztgt" {
        LOCAL k IS ROUND(o2Val["ztgt"]).
        IF k < 0 OR k >= o2zV:LENGTH { RETURN. }
        SET TARGET TO o2zV[k].
        WAIT 0.
        o2zGetNav().
        IF NOT o2zNav["ok"] { o2qSay("TARGET: " + o2zNav["why"], "Y"). RETURN. }
        o2zTgtChk().
        IF NOT o2zAsk { o2qSay("TARGET " + o2zNm(o2zNav["name"], 30) + ": SOLVE", "V"). }
        RETURN.
    }
    IF id = "znext" {
        o2qSay(CHOOSE "AFTER A CUTOFF: THE NEXT BURN LOADS BY ITSELF, ARM IT" IF o2Val["znext"] > 0.5 ELSE "AFTER A CUTOFF: LOAD THE NEXT BURN BY HAND", "V").
        o2zSave().
        RETURN.
    }
    SET o2zP TO LEXICON().                   // the plan was for the old values
    SET o2zAuto TO 0.
    IF id = "zleg" {
        SET o2zS["leg"] TO ROUND(o2Val["zleg"]).
        IF o2zS["leg"] = 0 { SET o2zS["t3"] TO 0. SET o2zS["t4"] TO 0. SET o2zS["t2"] TO 0. SET o2zS["trl"] TO 0. }   // chosen by hand: a plan from the start
        IF o2zS["leg"] = 2 { SET o2zS["t4"] TO 0. SET o2zS["t2"] TO 0. }     // TI as soon as it can be
        o2qSay("LEG " + O2Z_LEGS[o2zS["leg"]] + ": SOLVE", "V").
    }
    IF id = "zrev" { SET o2zS["t3"] TO 0. SET o2zS["trl"] TO 0. o2qSay(CHOOSE "NSR AUTO: SOLVE" IF o2Val["zrev"] < 0.5 ELSE "NSR IN " + ROUND(o2Val["zrev"]) + " REVS: SOLVE", "V"). }
    o2zSave().
}
FUNCTION o2zAct {                            // an action pressed (o2qAct): TRUE when it was ours
    PARAMETER id.
    IF id = "rndz" { o2zScan(TRUE). o2qGo("RNDZ"). RETURN TRUE. }
    IF id = "zsolve" { o2zSolve(). RETURN TRUE. }
    IF id = "zload" { o2zLoad(). RETURN TRUE. }
    IF id = "znew" OR id = "zkeep" {
        IF o2qSeq <> "" { o2qSay("NOT WHILE A BURN SEQUENCE RUNS", "Y"). RETURN TRUE. }
        IF id = "znew" { o2zGetNav(). IF o2zNav["ok"] { o2zNew(). o2qSay("TARGET " + o2zNm(o2zNav["name"], 30) + ": SOLVE", "V"). } }
        ELSE IF o2zBack() { SET o2zAsk TO FALSE. o2zTr:CLEAR(). o2qSay("TARGET " + o2zNm(o2zS["tgt"], 30) + ": THE PLAN GOES ON", "V"). }
        ELSE { o2qSay("TARGET " + o2zNm(o2zS["tgt"], 30) + " NOT FOUND", "Y"). }
        RETURN TRUE.
    }
    IF id = "zstkp" {
        IF PX_ON { pxOff("OFF"). RETURN TRUE. }
        IF o2qSeq <> "" { o2qSay("NOT WHILE A BURN SEQUENCE RUNS", "Y"). RETURN TRUE. }
        pxStkp(FALSE).
        RETURN TRUE.
    }
    RETURN FALSE.
}

// ---- the plan
FUNCTION o2zRMin {                           // m: the lowest radius the phasing may use: 10 km over the air, or where we are when that is lower
    LOCAL el IS o2qEls().
    LOCAL top IS SHIP:BODY:RADIUS + (CHOOSE SHIP:BODY:ATM:HEIGHT IF SHIP:BODY:ATM:EXISTS ELSE 5000) + 10000.
    RETURN MIN(top, el["rp"] - 1000).
}
FUNCTION o2zSolve {
    PARAMETER auto IS FALSE.
    SET o2zAuto TO 0.
    IF o2qSeq <> "" { o2qSay("NOT WHILE A BURN SEQUENCE RUNS", "Y"). RETURN. }
    o2zGetNav().
    IF NOT o2zNav["ok"] { o2qSay("RNDZ: " + o2zNav["why"], "Y"). RETURN. }
    o2zTgtChk().
    IF o2zAsk { o2qSay("NEW TGT OR KEEP TGT FIRST", "Y"). RETURN. }
    IF o2zS["leg"] > 4 { o2qSay("RNDZ COMPLETE: PICK A LEG TO GO ON", "Y"). RETURN. }
    LOCAL ofs IS LIST(o2Val["zox"], o2Val["zoy"], o2Val["zoz"]).
    IF V(ofs[0], ofs[1], ofs[2]):MAG < O2Z_MINOFF { o2qSay("T2 OFFSET UNDER " + O2Z_MINOFF + " M", "Y"). RETURN. }
    IF o2zOn { o2zH:CANCEL(). }
    LOCAL lg IS o2zS["leg"].
    SET o2zH TO ADDONS:KALS:RNDZSOLVE(LEXICON("leg", lg, "revs", ROUND(o2Val["zrev"]), "off", ofs, "lead", O2Z_LEAD[lg], "rmin", o2zRMin(), "trail", CHOOSE o2zS["trl"] IF o2zS["trl"] > 0 ELSE O2Z_TRL,
        "t3", o2zS["t3"], "t4", o2zS["t4"], "t2", o2zS["t2"], "j2", O2Q_J2, "rj2", O2Q_RJ2, "pole", o2qNorth(), "lh", O2_LH)).
    SET o2zOn TO TRUE.
    SET o2zOnA TO auto.
    SET o2zLd TO FALSE.
    SET o2zOnLeg TO lg.
    o2qLogLine("RNDZ SOLVE " + O2Z_LEGS[lg] + (CHOOSE " (after the burn)" IF auto ELSE "") + ": T3 " + ROUND(o2zS["t3"], 1) + ", T4 " + ROUND(o2zS["t4"], 1) + ", T2 " + ROUND(o2zS["t2"], 1)
        + ", range " + ROUND(o2zNav["rng"], 1) + " m, X / Y / Z " + ROUND(o2zNav["x"], 1) + " / " + ROUND(o2zNav["y"], 1) + " / " + ROUND(o2zNav["z"], 1) + " m, phase " + ROUND(o2zNav["ph"], 4)
        + " deg, planes " + ROUND(o2zNav["wd"], 4) + " deg").
    o2qSay("RNDZ SOLVING ...", "V").
}
FUNCTION o2zBdN { PARAMETER b. RETURN b["nm"] + " " + o2F(b["mag"], 1, CHOOSE 2 IF b["mag"] < 10 ELSE 1) + " M/S". }
FUNCTION o2zPoll {                           // the main loop's step
    IF o2qSeq = "" AND o2qPage <> "RNDZ" AND uiRt() - o2zCkT > 2 {        // (on the page o2zPg looks)
        SET o2zCkT TO uiRt().
        IF o2zHeld() { o2zGetNav(). o2zTgtChk(). }
    }
    IF o2zAuto > 0 AND TIME:SECONDS >= o2zAuto AND o2qSeq = "" AND KUNIVERSE:TIMEWARP:RATE = 1 AND NOT o2zOn AND NOT o2zAsk { o2zSolve(TRUE). }
    IF o2zLd AND o2qSeq = "" AND NOT o2zAsk AND NOT o2Typ AND NOT o2DdOn { SET o2zLd TO FALSE. o2zLoad(TRUE). }     // not under the crew's typing
    IF NOT o2zOn { RETURN. }
    IF NOT o2zH:DONE { RETURN. }
    SET o2zOn TO FALSE.
    IF o2zOnLeg <> o2zS["leg"] { RETURN. }   // the leg was changed while it ran
    IF o2zH:ERROR <> "" {
        SET o2zP TO LEXICON().
        o2qSay("RNDZ: " + o2zH:ERROR:TOUPPER, "Y").
        o2qLogLine("RNDZ SOLVE failed in " + ROUND(o2zH:MS) + " ms: " + o2zH:ERROR).
        RETURN.
    }
    SET o2zP TO o2zH:RESULT.
    SET o2zP["leg"] TO o2zOnLeg.
    LOCAL bs IS o2zP["burns"].
    o2qLogLine("RNDZ PLAN in " + ROUND(o2zP["ms"]) + " ms: " + ROUND(o2zP["tot"], 2) + " m/s, NSR UT " + ROUND(o2zP["t3"], 1) + " (" + ROUND(o2zP["revs"], 2) + " revs), TI UT "
        + ROUND(o2zP["t4"], 1) + ", T2 UT " + ROUND(o2zP["t2"], 1) + ", planes at NSR " + ROUND(o2zP["wedge"], 4) + " deg, arrival " + ROUND(o2zP["varr"], 3) + " m/s, nearest "
        + ROUND(o2zP["minr"]) + " m, NSR " + ROUND(o2zP["trail"]) + " m behind, the pass before it " + ROUND(o2zP["pass"]) + " m").
    IF o2zP["pass"] >= 0 AND o2zP["pass"] < O2Z_PASS { o2qSay("RNDZ: PASSES " + ROUND(o2zP["pass"]) + " M FROM THE TARGET BEFORE NSR", "Y"). }
    FOR b IN bs { o2qLogLine("  " + b["nm"]:PADRIGHT(4) + " UT " + ROUND(b["ut"], 1) + " DV " + ROUND(b["dvl"][0], 3) + " / " + ROUND(b["dvl"][1], 3) + " / " + ROUND(b["dvl"][2], 3) + " = " + ROUND(b["mag"], 3) + " m/s"). }
    o2qSay("RNDZ OK: " + o2zBdN(bs[0]) + " IN " + o2zHms(bs[0]["ut"] - TIME:SECONDS) + ", " + o2F(o2zP["tot"], 1, 1) + " M/S IN ALL", "V").
    SET o2zLd TO o2zOnA AND o2Val["znext"] > 0.5.
}
FUNCTION o2zHms { PARAMETER s. RETURN o2Cd(-MAX(0, s)):SUBSTRING(1, 8). }
FUNCTION o2zOms { PARAMETER b. RETURN b["mag"] > O2J_AUTO OR NOT o2jHas(). }
FUNCTION o2zTb { PARAMETER b. RETURN CHOOSE o2qTbOms(b["mag"]) IF o2zOms(b) ELSE o2jTb(b["mag"]). }
FUNCTION o2zCan {                            // "" = the plan's next burn can still be flown
    IF o2zP:LENGTH = 0 { RETURN "SOLVE FIRST". }
    LOCAL b IS o2zP["burns"][0].
    IF b["ut"] - o2zTb(b) / 2 < TIME:SECONDS + (CHOOSE O2Q_MIN_LEAD + 30 IF o2zOms(b) ELSE O2J_MIN + 15) { RETURN b["nm"] + " IS TOO CLOSE: SOLVE AGAIN". }
    RETURN "".
}
FUNCTION o2zLoad {                           // the plan into the flight-plan tree, its next burn into MNVR EXEC
    PARAMETER auto IS FALSE.                 // NEXT AUTO: the page stays, and so does a burn the crew has loaded there meanwhile
    IF o2qSeq <> "" { o2qSay("NOT WHILE A BURN SEQUENCE RUNS", "Y"). RETURN. }
    LOCAL wy IS o2zCan().
    IF wy <> "" { o2qSay(wy, "Y"). RETURN. }
    LOCAL keep IS auto AND o2qLoaded() AND (o2qArmed OR o2qLoad["tag"] <> "RNDZ").
    IF NOT keep AND o2qLoaded() AND o2qLoad["tag"] = "RNDZ" { SET o2qLoad TO LEXICON(). }      // the burn of the plan this one replaces
    o2zTreeDel().
    LOCAL par IS 0.
    LOCAL first IS -1.
    LOCAL nms IS LIST().
    FOR b IN o2zP["burns"] {
        LOCAL id IS o2flAdd(par, "O", b["nm"], b["ut"], b["ut"], b["dvl"]:COPY, o2Els(b["r"], b["v"] + b["dv"], o2qMu(), o2qNorth(), o2qEqx()), "RZ" + ROUND(b["ut"]) + "@" + par, o2zTb(b), TRUE).
        IF first < 0 { SET first TO id. }
        SET par TO id.
        nms:ADD(b["nm"]).
    }
    o2flSetPath(first).
    o2qFpPersist().
    SET o2zS["nms"] TO nms.
    SET o2zS["pend"] TO LIST(o2zP["t3"], o2zP["t4"], o2zP["t2"], o2zP["trail"]).   // the plan's times hold once this burn is flown
    o2zSave().
    LOCAL b0 IS o2zP["burns"][0].
    IF keep { o2qSay(b0["nm"] + " IN FPLN TREE ONLY: MNVR EXEC HOLDS " + o2qLoad["src"], "Y"). RETURN. }
    o2qMnvrSet("RNDZ " + b0["nm"], "", "RNDZ", b0["ut"], b0["dvl"], b0["nm"], first, TRUE).
    IF NOT auto { o2qGo("MNVR"). }
    o2qSay(b0["nm"] + " LOADED ON THE " + (CHOOSE "RCS" IF o2jSel() ELSE "OMS") + ": ARM WHEN READY", "V").
}
FUNCTION o2zFlown {                          // o2qSeqEnd: a rendezvous burn nm ended (dn of tot m/s given): the leg moves on, the rest is solved again from the real orbit
    PARAMETER nm, dn, tot.
    SET o2zP TO LEXICON().
    SET o2zAuto TO TIME:SECONDS + O2Z_AGAIN.
    IF dn < 0.5 * tot { o2qLogLine("RNDZ: " + nm + " gave " + ROUND(dn, 2) + " of " + ROUND(tot, 2) + " m/s: the leg stays"). RETURN. }
    SET o2zS["t3"] TO o2zS["pend"][0]. SET o2zS["t4"] TO o2zS["pend"][1]. SET o2zS["t2"] TO o2zS["pend"][2]. SET o2zS["trl"] TO o2zS["pend"][3].
    LOCAL ns IS o2zS["nms"].
    LOCAL ix IS ns:INDEXOF(nm).
    LOCAL more IS FALSE.                     // a phasing burn still to come
    IF ix >= 0 { FROM { LOCAL i IS ix + 1. } UNTIL i >= ns:LENGTH STEP { SET i TO i + 1. } DO { IF ns[i] = "NH" OR ns[i] = "NPC" { SET more TO TRUE. } } }
    LOCAL lg IS o2zS["leg"].
    IF nm = "NC" OR nm = "NPC" OR nm = "NH" { SET lg TO CHOOSE 0 IF more ELSE 1. }
    ELSE IF nm = "NCC" { SET lg TO 1. }
    ELSE IF nm = "NSR" { SET lg TO 2. }
    ELSE IF nm = "TI" OR nm = "MC" { SET lg TO 3. }
    ELSE IF nm = "BRK" { SET lg TO 5. SET o2zAuto TO 0. }
    SET o2zS["leg"] TO lg.
    SET o2Val["zleg"] TO MIN(4, lg).
    o2zSave().
    o2qLogLine("RNDZ: " + nm + " flown, leg " + (CHOOSE O2Z_LEGS[lg] IF lg < 5 ELSE "DONE")).
    IF lg = 5 { o2qSay("RNDZ COMPLETE: STKP ON ORBIT TGT OR PDRS", "V"). }
}

// ---- the page
FUNCTION o2zPg {
    o2zGetNav().
    LOCAL nav IS o2zNav.
    LOCAL ok IS nav["ok"].
    o2zTgtChk().                             // picked elsewhere (the map, a docking port of another vessel)
    o2zScan().
    LOCAL ro IS o2qSeq <> "".
    LOCAL P IS o2zP.
    LOCAL has IS P:LENGTH > 0 AND NOT o2zAsk.
    LOCAL mine IS ok AND NOT o2zAsk.         // the target is the plan's
    LOCAL pg IS o2PgNew().
    o2qHead(pg, "2021/034/", "ORBIT TGT", CHOOSE P["burns"][0]["ut"] IF has ELSE 0).
    // the target
    o2Seg(pg, 2, 1, "TGT").
    LOCAL ix IS -1.
    IF ok { FROM { LOCAL i IS 0. } UNTIL i >= o2zV:LENGTH OR ix >= 0 STEP { SET i TO i + 1. } DO { IF o2zV[i]:NAME = nav["name"] { SET ix TO i. } } }
    SET o2Val["ztgt"] TO ix.
    LOCAL tn IS CHOOSE o2zNm(nav["name"], 34) IF ok ELSE "- NONE (SELECT)".
    IF o2zW:LENGTH > 0 { o2Drop(pg, "ztgt", 2, 8, tn, o2zW, NOT ro AND o2zHas()). }
    ELSE { o2Read(pg, 2, 8, CHOOSE tn IF ok ELSE "NO OTHER VESSEL IN THIS ORBIT", CHOOSE "V" IF ok ELSE "D"). }
    o2Seg(pg, 3, 1, "RNG"). o2Seg(pg, 3, 27, "RDOT").
    o2Seg(pg, 4, 1, "PHASE"). o2Seg(pg, 4, 27, "PLANE").
    o2Seg(pg, 5, 1, "X"). o2Seg(pg, 5, 16, "Y"). o2Seg(pg, 5, 30, "Z").
    IF ok {
        LOCAL km IS nav["rng"] >= 10000.
        o2Read(pg, 3, 8, CHOOSE o2F(nav["rng"] / 1000, 9, 2) IF km ELSE o2F(nav["rng"], 9, 1)). o2Seg(pg, 3, 18, CHOOSE "km" IF km ELSE "m").
        o2Read(pg, 3, 33, o2Sv(nav["rr"], 7, CHOOSE 1 IF ABS(nav["rr"]) >= 100 ELSE 2)). o2Seg(pg, 3, 41, "m/s").
        o2Read(pg, 4, 8, o2Sv(nav["ph"], 9, 3)). o2Seg(pg, 4, 18, "deg").
        o2Read(pg, 4, 33, o2F(nav["wd"], 7, 3)). o2Seg(pg, 4, 41, "deg").
        LOCAL un IS CHOOSE 1000 IF km ELSE 1.
        o2Read(pg, 5, 3, o2Sv(nav["x"] / un, 9, 1)).
        o2Read(pg, 5, 18, o2Sv(nav["y"] / un, 9, 1)).
        o2Read(pg, 5, 32, o2Sv(nav["z"] / un, 8, 1)). o2Seg(pg, 5, 41, CHOOSE "km" IF km ELSE "m").
    } ELSE {
        FOR c IN LIST(LIST(3, 8), LIST(3, 33), LIST(4, 8), LIST(4, 33), LIST(5, 3), LIST(5, 18), LIST(5, 32)) { o2Read(pg, c[0], c[1], " ---.-", "D"). }
        IF HASTARGET { o2Read(pg, 3, 8, nav["why"], "Y"). }
    }
    // what is asked for
    o2Seg(pg, 7, 1, "LEG").
    o2Choice(pg, "zleg", 7, LIST(LIST(8, "PHASE"), LIST(15, "NSR"), LIST(20, "TI"), LIST(24, "MC"), LIST(28, "BRK")), mine AND NOT ro).
    IF o2zS["leg"] = 5 { o2Read(pg, 7, 34, "COMPLETE"). }
    o2Seg(pg, 8, 1, "REVS"). o2Num(pg, "zrev", 8, 8, CHOOSE "AUTO" IF o2Val["zrev"] < 0.5 ELSE o2F(o2Val["zrev"], 4, 0), mine AND NOT ro AND o2zS["leg"] = 0).
    o2Seg(pg, 8, 14, "T2 X"). o2Num(pg, "zox", 8, 19, o2Sv(o2Val["zox"], 6, 0), NOT ro AND NOT o2zAsk).
    o2Seg(pg, 8, 27, "Y"). o2Num(pg, "zoy", 8, 29, o2Sv(o2Val["zoy"], 5, 0), NOT ro AND NOT o2zAsk).
    o2Seg(pg, 8, 36, "Z"). o2Num(pg, "zoz", 8, 38, o2Sv(o2Val["zoz"], 5, 0), NOT ro AND NOT o2zAsk). o2Seg(pg, 8, 44, "m").
    // the burns
    o2Seg(pg, 9, 1, "BURN  TIG             DVX    DVY    DVZ    TOT").
    IF has {
        LOCAL rw IS 10.
        FOR b IN P["burns"] {
            IF rw < 16 {
                LOCAL cl IS CHOOSE "D" IF b["ut"] < TIME:SECONDS ELSE "V".
                LOCAL dc IS CHOOSE 1 IF b["mag"] >= 10 ELSE 2.
                o2Seg(pg, rw, 1, b["nm"], CHOOSE "S" IF rw = 10 ELSE "L").
                o2Read(pg, rw, 6, o2Met(o2qMetOf(b["ut"] - o2zTb(b) / 2)), cl).
                FROM { LOCAL i IS 0. } UNTIL i > 2 STEP { SET i TO i + 1. } DO { o2Read(pg, rw, 19 + 7 * i, o2Sv(b["dvl"][i], 6, dc), cl). }
                o2Read(pg, rw, 40, o2F(b["mag"], 6, dc), cl).
                IF NOT o2zOms(b) { o2Seg(pg, rw, 47, "RCS", "D"). }
                SET rw TO rw + 1.
            }
        }
        o2Seg(pg, 16, 1, "T2"). o2Read(pg, 16, 6, o2Met(o2qMetOf(P["t2"]))).
        o2Seg(pg, 16, 22, "OMS"). o2Read(pg, 16, 26, o2F(o2zDv, 5, 0), CHOOSE "Y" IF P["tot"] > 0.9 * o2zDv ELSE "V"). o2Seg(pg, 16, 32, "m/s").
        o2Read(pg, 16, 40, o2F(P["tot"], 6, 1)).
    } ELSE IF o2zAsk {
        o2Read(pg, 10, 6, "THE PLAN IS FOR " + o2zNm(o2zS["tgt"], 26), "Y").
        o2Read(pg, 11, 6, "NEW TGT: IT GOES, ITS LOADED BURN TOO", "D").
        o2Read(pg, 12, 6, "KEEP TGT: BACK TO IT", "D").
    } ELSE { o2Read(pg, 10, 6, CHOOSE "SOLVING ..." IF o2zOn ELSE (CHOOSE "SOLVE" IF ok AND o2zS["leg"] < 5 ELSE "-"), "D"). }
    IF o2zAsk {
        o2Act(pg, "znew", 17, 1, "NEW TGT", NOT ro).
        o2Act(pg, "zkeep", 17, 11, "KEEP TGT", NOT ro).
    } ELSE {
        o2Act(pg, "zsolve", 17, 1, "SOLVE", ok AND NOT ro).
        o2Act(pg, "zload", 17, 9, "LOAD " + CHAR(8594) + " MNVR", has AND NOT ro).
    }
    o2Act(pg, "zstkp", 17, 23, "STKP", PX_ON OR (ok AND NOT ro AND nav["rng"] < O2Z_STK)).
    IF PX_ON { LOCAL sg IS pg["seg"][pg["seg"]:LENGTH - 1]. SET sg[3] TO "S". }
    o2Seg(pg, 17, 30, "NEXT").
    o2Choice(pg, "znext", 17, LIST(LIST(35, "MAN"), LIST(39, "AUTO"))).
    o2qMsgRow(pg, 18).
    RETURN pg.
}

// ---- the view
FUNCTION o2zTigUt { IF o2zP:LENGTH = 0 OR o2zAsk { RETURN 0. } RETURN o2zP["burns"][0]["ut"]. }     // the TIG tick on our orbit
FUNCTION o2zConic {                          // the target's orbit, empty without one
    IF NOT o2zNav["ok"] { RETURN LEXICON(). }
    RETURN o2Els(o2zNav["rt"], o2zNav["vt"], o2qMu(), o2qNorth(), o2qEqx()).
}
FUNCTION o2zView {
    IF o2zNav["ok"] AND o2zNav["rng"] < O2Z_NEAR { o2zRel(). RETURN. }
    o2qView(o2zConic()).
}
FUNCTION o2zRel {                            // the relative motion in the target's LVLH
    LOCAL x IS o2zNav["x"].
    LOCAL z IS o2zNav["z"].
    LOCAL now IS TIME:SECONDS.
    LOCAL way IS CHOOSE o2zP["path"] IF o2zP:LENGTH > 0 AND NOT o2zAsk ELSE LIST().
    LOCAL big IS MAX(ABS(x), ABS(z)).
    IF o2zS["leg"] >= 2 { FOR pt IN way { SET big TO MAX(big, MAX(ABS(pt[0]), ABS(pt[1]))). } }
    LOCAL w IS 100.
    FOR s IN LIST(200, 500, 1000, 2000, 5000, 10000, 20000, 50000) { IF big > 0.92 * w { SET w TO s. } }
    LOCAL n IS o2zTr:LENGTH.
    IF now < o2zTrT { o2zTr:CLEAR(). SET n TO 0. }
    LOCAL far IS TRUE.
    IF n > 0 { SET far TO MAX(ABS(o2zTr[n - 1][0] - x), ABS(o2zTr[n - 1][1] - z)) > w / 20. }
    IF far { o2zTr:ADD(LIST(x, z)). SET o2zTrT TO now. IF n >= 60 { o2zTr:REMOVE(0). } }
    LOCAL cx IS O2Q_VIEW_CX. LOCAL cy IS O2Q_VIEW_CY. LOCAL vr IS O2Q_VIEW_R.
    LOCAL k IS vr / w.
    LOCAL j IS 0.
    FROM { LOCAL i IS -9. } UNTIL i > 9 STEP { SET i TO i + 1. } DO {     // V-BAR and R-BAR
        IF i <> 0 {
            o2SprPut(j, "dot_w", cx + i * vr / 9, cy). SET j TO j + 1.
            o2SprPut(j, "dot_w", cx, cy + i * vr / 9). SET j TO j + 1.
        }
    }
    FOR pt IN o2zTr { IF ABS(pt[0]) <= w AND ABS(pt[1]) <= w { o2SprPut(j, "dot_g", cx + pt[0] * k, cy + pt[1] * k). SET j TO j + 1. } }
    FOR pt IN way { IF ABS(pt[0]) <= w AND ABS(pt[1]) <= w { o2SprPut(j, "dot_y", cx + pt[0] * k, cy + pt[1] * k). SET j TO j + 1. } }
    IF ABS(o2Val["zox"]) <= w AND ABS(o2Val["zoz"]) <= w { o2SprPut(j, "gx", cx + o2Val["zox"] * k, cy + o2Val["zoz"] * k). SET j TO j + 1. }
    o2SprPut(j, "gring", cx, cy). SET j TO j + 1.
    o2SprPut(j, "tri", cx + x * k, cy + z * k). SET j TO j + 1.
    o2SprTxt(j, "V-BAR", cx + vr - 14, cy - 12, "#c4ffc4", 60). SET j TO j + 1.
    o2SprTxt(j, "R-BAR", cx + 30, cy + vr - 4, "#c4ffc4", 60). SET j TO j + 1.
    o2SprTxt(j, "TGT LVLH   +-<color=#a6f8a6>" + (CHOOSE w IF w < 1000 ELSE w / 1000) + "</color> " + (CHOOSE "m" IF w < 1000 ELSE "km"), cx, o2ViewCapY(cy, vr, 0), "#3ce03c", 270). SET j TO j + 1.
    IF way:LENGTH > 0 { o2SprTxt(j, "NEAREST <color=#a6f8a6>" + o2F(o2zP["minr"], 1, 0) + "</color> m   ARRIVAL <color=#a6f8a6>" + o2F(o2zP["varr"], 1, 2) + "</color> m/s", cx, o2ViewCapY(cy, vr, 1), "#3ce03c", 270). SET j TO j + 1. }
    o2SprFrom(j).
}
