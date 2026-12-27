@LAZYGLOBAL OFF.
// lib_o2rcsb.ks -- MNVR EXEC's RCS BURN (OMS / RCS: the fourth choice of the page's OMS row). A small burn flown on the primary jets in all
// three body axes at once, in the attitude the DAP holds: no turn to a burn attitude, no OMS, no gimbals. For the rendezvous' last burns (ORBIT TGT:
// TI, the midcourse corrections, the braking) and any other burn up to O2J_MAX.
// The loop is KalsCoproc's (coproc/RcsBurn.cs: ADDONS:KALS:RCSBURN / RCSBCYC): each physics tick the jets' own summed velocity change comes off VGO and the
// translation command nulls what is left, with a counter-turn, as the jets do not push through the centre of mass.
// Here: when the choice is offered, EXEC's checks, the sequence's steps and the end, which is ops2q's own (o2qSeqEnd).
// THE SEQUENCE (o2qSeq): RWARP the rails warp to TIG - O2J_LEAD, the hold's rate kept through it (RAILSARM HOLD: TRACK / LVLH still point after it), RWAIT to
// TIG - O2J_ARM, RBURN the jets. CUT OFF ends it in any of them. PEG 7: the planned dV in the LVLH frame at the burn's centre.
// Needs ops2q.ks's functions and globals; called from its loop only.
GLOBAL O2J_MAX IS 10.                        // m/s: the RCS is offered up to here (3 - 6 units of monopropellant and 5 - 7 s a m/s)
GLOBAL O2J_AUTO IS 4.                        // m/s: a rendezvous burn up to here is loaded with RCS selected
GLOBAL O2J_LEAD IS 40.                       // s before TIG: the warp ends
GLOBAL O2J_MIN IS 15.                        // s: EXEC needs TIG at least this far ahead
GLOBAL O2J_ARM IS 3.                         // s before TIG: the burn goes to the DLL
GLOBAL O2J_ACC IS 0.15.                      // m/s2: a burn's planned length (the DLL's own RCSBLEN for VGO's live TGO)
GLOBAL O2J_GUARD IS 90.                      // s before TIG a warp of the pilot's is stepped down to 1x (the OMS: O2Q_GUARD_LEAD)

FUNCTION o2jHas { RETURN o2qFbwHas("RCSBURN") AND o2qFbwHas("RCSBCYC"). }
FUNCTION o2jSel { RETURN ROUND(o2Val["oms"]) = 3. }                // the page's choice
FUNCTION o2jSeq { RETURN o2qSeq <> "" AND o2qB:HASKEY("rcs") AND o2qB["rcs"]. }   // an RCS burn's sequence runs
FUNCTION o2jTb { PARAMETER dv. RETURN ABS(dv) / O2J_ACC + 1. }     // s
FUNCTION o2jWhy {                            // "" = the loaded burn may be flown on the RCS, else why not (ENT on the dim word says it)
    IF NOT o2qLoaded() { RETURN "RCS: NO BURN LOADED". }
    IF NOT o2jHas() { RETURN "RCS BURN: OLDER DLL (NO RCSBURN)". }
    IF o2qPeg4() { RETURN "RCS: NOT FOR A PEG 4 BURN". }
    IF o2qDvTot() > O2J_MAX { RETURN "RCS: UP TO " + O2J_MAX + " M/S, USE THE OMS". }
    RETURN "".
}
FUNCTION o2jPick {                           // o2qMnvrSet: the engines for a burn of tot m/s (a rendezvous burn picks the RCS itself when it is small)
    PARAMETER tot, tag.
    LOCAL want IS o2jSel().
    IF tag = "RNDZ" { SET want TO tot <= O2J_AUTO. }
    IF tot > O2J_MAX OR NOT o2jHas() { SET want TO FALSE. }
    IF want { SET o2Val["oms"] TO 3. }
    ELSE IF o2jSel() { SET o2Val["oms"] TO 0. o2qOmsSelFix(). }
}

FUNCTION o2jExec {                           // EXEC with RCS selected
    LOCAL ig IS o2qUtOf(o2Val["tig"]).
    LOCAL wy IS o2jWhy().
    IF wy <> "" { o2qSay(wy, "Y"). RETURN. }
    IF o2qDvTot() < 0.01 { o2qSay("NO DV TO BURN", "Y"). RETURN. }
    IF ig < TIME:SECONDS + O2J_MIN { o2qSay("TIG TOO CLOSE: NEEDS " + O2J_MIN + " S AHEAD", "Y"). RETURN. }
    IF PX_ON { pxOff("BURN EXEC"). }
    IF O2A_ON { o2qPdrsClose("BURN EXEC"). }
    IF NOT o2qDapOn { o2qSay("NO DAP: NO BURN", "R"). RETURN. }
    IF NOT o2qDapCs { o2qSay("RCS BURN: NOT WITH THE DAP IN kOS, USE THE OMS", "R"). RETURN. }   // the DLL's own DAP holds the attitude the jets push off
    SET o2qArmed TO FALSE.
    LOCAL dv IS o2qDv().
    LOCAL tb IS o2qTb(o2qDvTot()).
    LOCAL ct IS ig + tb / 2.
    SET o2qB TO LEXICON("ig", ig, "tb", tb, "dv", dv:COPY, "peg", o2pNew(dv, o2qFrameAt(ct)), "gn", "PEG 7", "eng", LIST(), "ek", LIST(),
        "ea", o2qAfter(ct, dv), "src", o2qLoad["src"], "tree", o2qLoad["tree"], "node", o2qLoad["node"], "type", o2qLoad["type"], "tag", o2qLoad["tag"],
        "d", o2qLoad["d"], "lit", FALSE, "scalar", FALSE, "cutreq", FALSE, "n", 0, "why", "", "t0", 0, "tcut", 0, "ag6", FALSE,
        "wut", 0, "wend", -1, "wn", 0, "wnl", FALSE, "ig0", ig, "rails", FALSE, "held", FALSE, "ovr", FALSE, "heldt", 0, "rcs", TRUE, "wto", FALSE).
    SET o2qB["bk"] TO o2bKey(o2qLoad["file"], o2qLoad["d"], FALSE).
    o2bPut("EXEC", o2qB["bk"], ig, 0, o2qDvTot(), "-").
    SET o2qRes TO LEXICON().
    SET o2qP8 TO LEXICON().
    o2qLogLine("EXEC RCS " + o2qB["src"] + ": TIG UT " + ROUND(ig, 2) + ", LVLH DV " + ROUND(dv[0], 3) + " / " + ROUND(dv[1], 3) + " / " + ROUND(dv[2], 3)
        + " at the centre UT " + ROUND(ct, 2) + ", tb " + ROUND(tb, 1) + " s, DAP " + o2qDap["mode"] + " " + o2qDap["hold"] + ", MONOPROP " + ROUND(SHIP:MONOPROPELLANT, 1)).
    IF o2qDap["hold"] = "FREE" { o2qDapHold("INRTL"). }                 // the jets push off the c.g.: something must hold the attitude
    IF ig - TIME:SECONDS > O2J_LEAD + 20 {
        o2qPhase("RWARP", "WARP TO TIG" + o2Cd(O2J_LEAD)).
        SET o2qB["wut"] TO ig - O2J_LEAD.
        o2jWarp().
    } ELSE { o2qPhase("RWAIT", "RCS BURN: TIG" + o2Cd(ig - TIME:SECONDS)). }
}
FUNCTION o2jWarp {                           // the rails warp under the hold: asked for as the pilot does, the DLL then settles the rate onto the hold's first (a WARPTO goes past
    IF o2qRailsArm("HOLD") = "" { SET o2qB["rails"] TO TRUE. ADDONS:KALS:RAILSWATCH(TRUE). }     // that: a few 0.01 deg/s stay, tens of degrees in a long coast)
    SET KUNIVERSE:TIMEWARP:MODE TO "RAILS".
    SET KUNIVERSE:TIMEWARP:WARP TO 1.
    SET o2qB["wto"] TO FALSE.                // on rails the WARPTO takes over
    SET o2qB["wend"] TO -1.
    SET o2qSeqT TO TIME:SECONDS.
}
FUNCTION o2jSettling { IF NOT o2qFbwHas("RAILSSETTLING") { RETURN FALSE. } RETURN ADDONS:KALS:RAILSSETTLING. }

FUNCTION o2jTick {                           // the main loop's step (o2qSeqTick)
    LOCAL now IS TIME:SECONDS.
    LOCAL ig IS o2qB["ig"].
    IF o2qB["rails"] { o2qRailsPoll(). }
    IF o2qSeq = "RWARP" {
        IF o2qB["wend"] < 0 {
            IF o2jSettling() { SET o2qSeqT TO now. RETURN. }             // the warp waits for the rate
            IF NOT o2qB["wto"] {
                IF now >= o2qB["wut"] - 5 { KUNIVERSE:TIMEWARP:CANCELWARP(). SET o2qB["wto"] TO TRUE. RETURN. }
                IF NOT SHIP:UNPACKED OR now - o2qSeqT > 10 { KUNIVERSE:TIMEWARP:WARPTO(o2qB["wut"]). SET o2qB["wto"] TO TRUE. SET o2qSeqT TO now. }
                RETURN.
            }
            IF now - o2qSeqT > 3 AND (now >= o2qB["wut"] - 1 OR KUNIVERSE:TIMEWARP:RATE = 1) AND KUNIVERSE:TIMEWARP:ISSETTLED {
                IF now < o2qB["wut"] - O2Q_WARP_EARLY AND o2qB["wn"] < O2Q_WARP_RETRY {
                    SET o2qB["wn"] TO o2qB["wn"] + 1.
                    o2qLogLine("WARP ENDED EARLY (" + ROUND(o2qB["wut"] - now) + " s short): RE-ISSUED " + o2qB["wn"] + " / " + O2Q_WARP_RETRY).
                    o2jWarp().
                    RETURN.
                }
                SET o2qB["wend"] TO now.
            }
            RETURN.
        }
        IF now - o2qB["wend"] >= 0.5 { o2qPhase("RWAIT", "RCS BURN: TIG" + o2Cd(ig - now)). }
        RETURN.
    }
    IF o2qSeq = "RWAIT" {
        o2pRefresh(o2qB["peg"], o2qFrameAt(MAX(now, ig + o2qB["tb"] / 2))).   // VGO in the live conic's frame
        IF KUNIVERSE:TIMEWARP:RATE > 1 OR now < ig - O2J_ARM { RETURN. }
        IF o2qVern["on"] { o2qVernSet(FALSE, FALSE). o2qSay("JET SEL PRI", "V"). }
        SAS OFF.
        RCS ON.
        LOCAL rs IS ADDONS:KALS:RCSBURN(LEXICON("dv", o2qB["peg"]["vgo"], "tig", ig)).
        IF rs <> "" { o2jStop(). o2qSay("RCS BURN: " + rs:TOUPPER, "R"). RETURN. }
        o2qStateLog("ign").
        o2qPhase("RBURN", "").
        RETURN.
    }
    IF o2qSeq = "RBURN" {
        LOCAL c IS ADDONS:KALS:RCSBCYC.                                   // the state, and the DLL's keep-alive
        SET o2qB["peg"]["vgo"] TO c["vgo"].
        SET o2qB["peg"]["sens"] TO c["sens"].
        IF c["ph"] = 1 { RETURN. }
        IF c["t0"] > 0 AND NOT o2qB["lit"] {
            SET o2qB["lit"] TO TRUE.
            SET o2qB["t0"] TO c["t0"].
            o2qSay("IGNITION RCS", "V").
        }
        IF c["ph"] = 2 { RETURN. }
        IF NOT o2qB["lit"] { o2jStop(). o2qSay("SEQUENCE STOPPED BEFORE TIG", "Y"). RETURN. }
        SET o2qB["tcut"] TO c["t1"].
        LOCAL wy IS c["why"].                // DAP, FBWOFF: nothing holds the attitude any more
        SET o2qB["why"] TO CHOOSE wy IF (wy = "CUT" OR wy = "CREW" OR wy = "TIME") ELSE (CHOOSE "DAP" IF (wy = "DAP" OR wy = "FBWOFF") ELSE "THRUST").
        o2qLogLine("RCS BURN END " + wy + ": " + c["n"] + " ticks, authority star / top / fore " + ROUND(c["auth"][0], 3) + " / " + ROUND(c["auth"][1], 3) + " / "
            + ROUND(c["auth"][2], 3) + " m/s2, MONOPROP " + ROUND(SHIP:MONOPROPELLANT, 1)).
        o2qSeqEnd().
    }
}
FUNCTION o2jCut {                            // CUT OFF in the sequence
    IF o2qSeq = "RBURN" { ADDONS:KALS:RCSBURN(LEXICON()). RETURN. }      // the next step sees the end (CREW)
    o2jStop().
    o2qSay("SEQUENCE STOPPED BEFORE TIG", "Y").
}
FUNCTION o2jStop {                           // nothing burnt: the sequence ends, the DAP flies on as it was
    IF KUNIVERSE:TIMEWARP:RATE > 1 { KUNIVERSE:TIMEWARP:CANCELWARP(). }
    IF o2jHas() { ADDONS:KALS:RCSBURN(LEXICON()). }
    o2qRailsPoll().
    o2qRailsOff().
    o2qLogLine("SEQ STOPPED in " + o2qSeq).
    SET o2qSeq TO "".
}
FUNCTION o2jTgo { RETURN CHOOSE ADDONS:KALS:RCSBLEN(o2qB["peg"]["vgo"]) IF o2qFbwHas("RCSBLEN") ELSE o2jTb(o2qB["peg"]["vgo"]:MAG). }
