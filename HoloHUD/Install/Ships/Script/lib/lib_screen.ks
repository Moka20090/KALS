@LAZYGLOBAL OFF.
// ============================================================================
//  LIB_SCREEN.KS  --  the screen size the displays are drawn for
// ============================================================================
//  The size is the GAME's own (T1126): ADDONS:KALS:SCREEN, UnityEngine.Screen.width / height (the window's drawing area when
//  windowed, the display mode when fullscreen), read once when a program loads this library. Only a DLL without that suffix
//  falls back to 0:/display.txt: one line with the screen size, e.g. 1920x1080; without the file 3840x2160. (Before T1126 only
//  display.txt was read, so a window of another size than the file said, or no file, drew the HUD for 3840x2160 on it.)
//  kOS GUI units are screen pixels (KSP's UI scale does not change them: checked at 4K; the game's UI scale is in SCR_INFO).
//  The HUD has one image set per screen size and HUD CAM field of view: hud/ for 3840x2160 through 60 deg, hud_<W>x<H>/ for
//  the other sizes, hud_<W>x<H>_fov<N>/ for the other fields of view (the installer builds them with hud_build.py; gen_hud.py
//  kos-hud <folder> --screen <W>x<H> --fov <N> on the development side). The field of view is 0:/hud_fov.txt's number
//  (hud_cal.ks saves it), 60 without the file.
//  A game size WITHOUT a set (SCR_OK FALSE): SCR_W / SCR_H are still the game's size (the windows are placed for it), a CAUTION
//  line says it once, and the HUD is not drawn (lib_hud's hdInit refuses): a HUD drawn for another size lands in the wrong
//  place and size on the screen. Without the DLL the old rule holds: a size without a set prints a warning and keeps
//  3840x2160 / 60 deg. A field of view without a set keeps 60 deg. The other windows are drawn at the GUI scale SCR_S (T1140, the end of this file).
//  Loaded by lib_hud.ks and lib_taemdisp.ks: RUNONCEPATH("0:/lib/lib_screen.ks").
// ============================================================================

RUNONCEPATH("0:/lib/lib_kmsg.ks").               // the terminal stays blank in flight (kmSay: the log + the window's MSG line)
GLOBAL SCR_W IS 3840.                       // px: the screen width
GLOBAL SCR_H IS 2160.                       // px: the screen height
GLOBAL SCR_HUD IS "hud/".                   // the HUD's folder in the archive (Ships/Script)
GLOBAL SCR_FOV IS 60.                       // deg: the HUD CAM's vertical field of view (the set drawn for it)
GLOBAL SCR_FOVS IS LIST(40, 60, 70).        // the fields of view hud_cal.ks offers (the installer builds each)
GLOBAL SCR_FOV_FILE IS "0:/hud_fov.txt".
GLOBAL SCR_OK IS TRUE.                      // a HUD set exists for SCR_W x SCR_H (FALSE: the HUD is not drawn)
GLOBAL SCR_GAME IS FALSE.                   // TRUE: SCR_W / SCR_H are the game's own size (ADDONS:KALS:SCREEN)
GLOBAL SCR_INFO IS "".                      // the game's screen, one line for the log: "1920x1080 windowed, UI scale 1.5"

// the HUD set's folder for a screen size and a field of view
FUNCTION scrHudDir {
    PARAMETER w, h, fov.
    IF fov <> 60 { RETURN "hud_" + w + "x" + h + "_fov" + fov + "/". }
    IF w = 3840 AND h = 2160 { RETURN "hud/". }
    RETURN "hud_" + w + "x" + h + "/".
}

// the game's screen: LIST(width, height, fullscreen 1/0, UI scale), or an empty list (no DLL, an older DLL, or it failed)
FUNCTION scrGame {
    IF ADDONS:HASSUFFIX("KALS") {
        IF ADDONS:KALS:AVAILABLE {
            IF ADDONS:KALS:HASSUFFIX("SCREEN") {
                LOCAL scrG IS ADDONS:KALS:SCREEN.
                IF scrG:LENGTH >= 4 {
                    IF scrG[0] >= 320 AND scrG[1] >= 200 { RETURN scrG. }
                }
            }
        }
    }
    RETURN LIST().
}

// the HUD's set folder for a size at 60 deg exists (3840x2160's hud/ always does)
FUNCTION scrHasSet {
    PARAMETER w, h.
    IF w = 3840 AND h = 2160 { RETURN TRUE. }
    RETURN EXISTS("0:/hud_" + w + "x" + h + "/hud_layout.txt").
}

LOCAL scrGm IS scrGame().
IF scrGm:LENGTH > 0 {
    LOCAL gW IS ROUND(scrGm[0]).
    LOCAL gH IS ROUND(scrGm[1]).
    SET SCR_GAME TO TRUE.
    SET SCR_W TO gW.
    SET SCR_H TO gH.
    SET SCR_INFO TO gW + "x" + gH + (CHOOSE " fullscreen" IF scrGm[2] > 0 ELSE " windowed") + ", UI scale " + ROUND(scrGm[3], 2).
    IF EXISTS("0:/display.txt") {
        LOCAL scrDt IS OPEN("0:/display.txt"):READALL:STRING:SPLIT(CHAR(10))[0]:TRIM:TOLOWER.
        IF scrDt <> gW + "x" + gH {
            kmSay("display.txt says '" + scrDt + "' but the game is " + gW + "x" + gH + " -- using the game's size", "I").
        }
    }
    IF scrHasSet(gW, gH) {
        SET SCR_HUD TO scrHudDir(gW, gH, 60).
    } ELSE {
        SET SCR_OK TO FALSE.
        kmSay("HUD: the game's screen is " + SCR_INFO + " and there is no HUD set for it (Ships/Script/hud_" + gW + "x" + gH + "/) -- the HUD is off; run the installer again at this resolution", "C").
    }
} ELSE IF EXISTS("0:/display.txt") {
    LOCAL scrTxt IS OPEN("0:/display.txt"):READALL:STRING:SPLIT(CHAR(10))[0]:TRIM:TOLOWER.
    LOCAL scrWh IS scrTxt:SPLIT("x").
    LOCAL scrW IS -1.
    LOCAL scrH IS -1.
    IF scrWh:LENGTH = 2 {
        SET scrW TO scrWh[0]:TRIM:TONUMBER(-1).
        SET scrH TO scrWh[1]:TRIM:TONUMBER(-1).
    }
    IF NOT (scrW = 3840 AND scrH = 2160) {
        IF scrW > 0 AND scrH > 0 AND EXISTS("0:/hud_" + scrW + "x" + scrH + "/hud_layout.txt") {
            SET SCR_W TO scrW.
            SET SCR_H TO scrH.
            SET SCR_HUD TO "hud_" + scrW + "x" + scrH + "/".
        } ELSE {
            kmSay("display.txt: no HUD set for '" + scrTxt + "' -- drawing for 3840x2160", "C").
        }
    }
}

IF SCR_OK AND EXISTS(SCR_FOV_FILE) {
    LOCAL scrFov IS ROUND(OPEN(SCR_FOV_FILE):READALL:STRING:SPLIT(CHAR(10))[0]:TRIM:TONUMBER(60)).
    IF scrFov <> 60 {
        IF EXISTS("0:/" + scrHudDir(SCR_W, SCR_H, scrFov) + "hud_layout.txt") {
            SET SCR_FOV TO scrFov.
            SET SCR_HUD TO scrHudDir(SCR_W, SCR_H, scrFov).
        } ELSE {
            kmSay("hud_fov.txt: no HUD set for " + scrFov + " deg on " + SCR_W + "x" + SCR_H + " -- drawing for 60 deg", "C").
        }
    }
}

// ---- the GUI scale (T1140): the display windows are laid out in 4K pixels and a smaller screen draws them too big. Below 2160 px
// of height every kOS window except the HUD's is drawn scaled by SCR_S (the DLL: ADDONS:KALS:GUISCALE, GUI.matrix) and the
// scripts keep laying out a VIRTUAL screen of SCR_VW x SCR_VH = the game's size / SCR_S: the default places (AD_Y, O2_Y, the C&W,
// the dock) use it, the HUD keeps the real size. 2160 px and up: SCR_S 1, SCR_VW / SCR_VH the game's, nothing patched.
// S = 0.60 at 1080 px, linear in the height up to 1.0 at 2160, 0.60 below 1080; 0:/display_scale.txt (one number, 0.3 .. 1)
// overrides it. Only with the DLL's GUISCALE suffix.
GLOBAL SCR_S IS 1.                          // the scale the windows are drawn at
GLOBAL SCR_VW IS SCR_W.                     // px: the virtual screen the windows are placed in
GLOBAL SCR_VH IS SCR_H.
GLOBAL SCR_S_MIN IS 0.6.                    // at 1080 px and below
GLOBAL SCR_FILE_S IS "0:/display_scale.txt".

FUNCTION scrScaleFor {
    PARAMETER h.
    IF h >= 2160 { RETURN 1. }
    RETURN MAX(SCR_S_MIN, SCR_S_MIN + (1 - SCR_S_MIN) * (h - 1080) / 1080).
}

IF SCR_GAME AND ADDONS:HASSUFFIX("KALS") {
    IF ADDONS:KALS:HASSUFFIX("GUISCALE") {
        LOCAL scrWant IS scrScaleFor(SCR_H).
        IF EXISTS(SCR_FILE_S) {
            LOCAL scrOv IS OPEN(SCR_FILE_S):READALL:STRING:SPLIT(CHAR(10))[0]:TRIM:TONUMBER(0).
            IF scrOv >= 0.3 AND scrOv <= 1 { SET scrWant TO scrOv. }
        }
        LOCAL scrErr IS ADDONS:KALS:GUISCALE(scrWant).
        IF scrErr = "" {
            SET SCR_S TO MIN(1, scrWant).
            SET SCR_VW TO ROUND(SCR_W / SCR_S).
            SET SCR_VH TO ROUND(SCR_H / SCR_S).
            IF SCR_S < 1 { SET SCR_INFO TO SCR_INFO + ", GUI scale " + ROUND(SCR_S, 3). }
        } ELSE {
            kmSay("GUI scale: " + scrErr + " -- the windows keep their pixel size", "C").
        }
    }
}
