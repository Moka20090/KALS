@LAZYGLOBAL OFF.
// lib_ascent_rndz.ks -- THE LAUNCH INTO ANOTHER VESSEL'S PLANE, for a rendezvous (ops2q's ORBIT TGT flies the rest). The launch box's ORBIT PLANE has the TARGET
// list (lib_ascent_gui): a vessel picked there gives the inclination, and the LAUNCH WINDOW is the moment the Earth has turned the pad under its plane, on the pass
// the box's NORTH / SOUTH takes: once a day each. The clock counts down to that liftoff and runs straight through T-30; there it holds only
// for what is not ready (the arms, the searches). In lib_ascent_cd the wait is one more hold reason (hold_x). At liftoff the plane PEG steers for is turned
// onto the target's own (ASC_PLANE_DLNG), so the seconds the count was off do not matter.
// THE PLANE: PEG's plane holds the pad at liftoff, turned east by the I-load ASC_PLANE_DLNG (asc_iyd): the ascent it was flown for. Here d = the turn that would put
// it into the target's plane when lifting off now. The pad goes east with the Earth, so d falls; the window is d = the I-load's. The target's node drifts (J2): it is
// taken where it will be at MECO. After MECO our own node, on the lower orbit, drifts faster than the target's (0.06 deg/h under one at 230 km, 0.13 at 400): we go
// in ahead of it by ASC_RZ_AHEAD of that, so that the planes meet where the rendezvous is (9 - 13 m/s less for NPC on average).
// Needs lib_ascent_peg.ks (asc_frame_new, asc_sample, asc_iyd) and lib_ascent_iload.ks.
GLOBAL ASC_RZ_TLATE IS 90.                   // s: a count that comes this much after the window still goes (PEG turns the plane by the rest), later: the next one
GLOBAL ASC_RZ_DMAX IS 1.0.                   // deg: the plane is turned from the I-load's by this at most, else not at all
GLOBAL ASC_RZ_MECO IS 275.                   // s from liftoff to MECO: where the target's node is taken
GLOBAL ASC_RZ_AHEAD IS 16200.                // s from MECO to where the two planes meet (NSR comes 2 - 9 h after it)
GLOBAL ASC_RZ_TGUARD IS 60.                  // s before the count: a time warp ends
GLOBAL ASC_RZ_V IS 0.                        // the target vessel (0: none)
GLOBAL ASC_RZ_N IS "".                       // its name ("": none)
GLOBAL ASC_RZ_U IS LIST(-1E9, 0, 0).         // the window at the last look (once a second): UT looked at, the UT the count starts at, s since the last window
GLOBAL ASC_RZ_TXT IS "".                     // the clock before T-30: T-hh:mm:ss to the window's liftoff ("": no window is waited for)

FUNCTION asc_rz_list {                       // the vessels in orbit about this body, no debris: LIST(vessel, ...)
  LOCAL out IS LIST().
  LOCAL all IS LIST().
  LIST TARGETS IN all.
  FOR vq IN all {
    IF vq:BODY:NAME = SHIP:BODY:NAME AND vq:STATUS = "ORBITING"
      AND NOT LIST("Debris", "Flag", "EVA", "SpaceObject", "Unknown", "DeployedScienceController", "DeployedSciencePart", "DeployedGroundPart", "DroppedPart"):CONTAINS(vq:TYPE) { out:ADD(vq). }
  }
  RETURN out.
}
FUNCTION asc_rz_h {                          // the target's unit angular momentum in ops1q's inertial axes ax (asc_sample's)
  PARAMETER vq, ax.
  RETURN VCRS(asc_to_i(ax, vq:POSITION - SHIP:BODY:POSITION), asc_to_i(ax, vq:VELOCITY:ORBIT)):NORMALIZED.
}
FUNCTION asc_rz_node {                       // deg/s: the node drift (J2) of an orbit: a m, e, inclination deg
  PARAMETER a, e, inc.
  LOCAL p IS a * (1 - e ^ 2).
  RETURN -1.5 * ASC_J2 * (ASC_R_J2 / p) ^ 2 * SQRT(SHIP:BODY:MU / a ^ 3) * (180 / CONSTANT:PI) * COS(inc).
}
// LIST(d, w, go): d deg 0 .. 360 (above), w deg/s it falls by, go s to the window's liftoff (0 .. a turn of the Earth); empty when the target's inclination has no pass
// over the pad that way (dir 1 north, -1 south).
FUNCTION asc_rz_win {
  PARAMETER vq, dir.
  LOCAL ut IS TIME:SECONDS.
  LOCAL fr IS asc_frame_new(ut).
  LOCAL sm IS asc_sample(fr, ut).
  LOCAL nt IS asc_rz_h(vq, sm[0]).
  LOCAL inc IS ARCCOS(MAX(-1, MIN(1, nt:Z))).
  LOCAL dir0 IS ASC_LAUNCH_DIR.
  SET ASC_LAUNCH_DIR TO dir.
  LOCAL np IS -asc_iyd(sm[1], inc, 0).
  SET ASC_LAUNCH_DIR TO dir0.
  IF np:MAG = 0 { RETURN LIST(). }
  LOCAL ob IS vq:ORBIT.
  LOCAL wn IS asc_rz_node(ob:SEMIMAJORAXIS, ob:ECCENTRICITY, inc).
  LOCAL wo IS asc_rz_node(SHIP:BODY:RADIUS + ASC_TGT_AP, 0, inc).      // ours, on the orbit OMS-2 makes
  LOCAL d IS ARCTAN2(nt:Y, nt:X) - ARCTAN2(np:Y, np:X) + wn * ASC_RZ_MECO + (wn - wo) * ASC_RZ_AHEAD.
  SET d TO MOD(MOD(d, 360) + 360, 360).
  LOCAL w IS fr["w"] - wn.
  RETURN LIST(d, w, MOD(d - ASC_PLANE_DLNG + 360, 360) / w).
}
FUNCTION asc_rz_late { PARAMETER wn. RETURN 360 / wn[1] - wn[2]. }     // s since the last window
FUNCTION asc_rz_hms {
  PARAMETER s.
  LOCAL t IS MAX(0, FLOOR(s)).
  RETURN ("" + FLOOR(t / 3600)):PADLEFT(2):REPLACE(" ", "0") + ":" + ("" + FLOOR(MOD(t, 3600) / 60)):PADLEFT(2):REPLACE(" ", "0") + ":" + ("" + MOD(t, 60)):PADLEFT(2):REPLACE(" ", "0").
}
FUNCTION asc_rz_guard {                      // a time warp toward the window steps down in time (togo s to the count)
  PARAMETER togo.
  LOCAL rt IS KUNIVERSE:TIMEWARP:RATE.
  IF rt <= 1 { RETURN. }
  IF togo < ASC_RZ_TGUARD { KUNIVERSE:TIMEWARP:CANCELWARP(). RETURN. }
  IF togo < ASC_RZ_TGUARD + 2 * rt AND KUNIVERSE:TIMEWARP:WARP > 0 AND KUNIVERSE:TIMEWARP:ISSETTLED { SET KUNIVERSE:TIMEWARP:WARP TO KUNIVERSE:TIMEWARP:WARP - 1. }   // 2 s of real time ahead
}
FUNCTION asc_rz_hold {                       // asc_pad, before the count's last 30 s: until the window's T-30 it is one more reason in hx, and the clock runs to it
  PARAMETER hx.
  SET ASC_RZ_TXT TO "".
  IF ASC_RZ_N = "" { RETURN hx. }
  LOCAL ut IS TIME:SECONDS.
  IF ut - ASC_RZ_U[0] >= 1 OR ut < ASC_RZ_U[0] {
    LOCAL wn IS asc_rz_win(ASC_RZ_V, ASC_LAUNCH_DIR).
    IF wn:LENGTH = 0 { RETURN hx. }
    SET ASC_RZ_U TO LIST(ut, ut + wn[2] - ASC_CD_T, asc_rz_late(wn)).
  }
  LOCAL togo IS ASC_RZ_U[1] - ut.
  IF togo <= 0 OR ASC_RZ_U[2] < ASC_RZ_TLATE - ASC_CD_T { RETURN hx. }
  asc_rz_guard(togo).
  SET ASC_RZ_TXT TO "T-" + asc_rz_hms(CEILING(togo + ASC_CD_T)).   // as the count's own seconds
  hx:ADD("WINDOW").
  RETURN hx.
}
FUNCTION asc_rz_lift {                       // at liftoff, before PEG's plane is set: ASC_PLANE_DLNG onto the target's plane. The line for the log, "" without a target
  IF ASC_RZ_N = "" { RETURN "". }
  LOCAL wn IS asc_rz_win(ASC_RZ_V, ASC_LAUNCH_DIR).
  IF wn:LENGTH = 0 { RETURN "#rndz," + ASC_RZ_N + ",no pass". }
  LOCAL d0 IS ASC_PLANE_DLNG.
  LOCAL x IS MOD(wn[0] - d0 + 540, 360) - 180.
  IF ABS(x) <= ASC_RZ_DMAX { SET ASC_PLANE_DLNG TO d0 + x. }     // lifted off outside the window (no countdown): the I-load's plane, the target's is out of reach
  RETURN "#rndz," + ASC_RZ_N + "," + ROUND(x, 4) + "," + ROUND(ASC_PLANE_DLNG, 4) + "," + ROUND(x / wn[1], 1) + "," + ROUND(ASC_TGT_INC, 4).   // the turn it takes, the plane flown, s early (+), the inclination
}
