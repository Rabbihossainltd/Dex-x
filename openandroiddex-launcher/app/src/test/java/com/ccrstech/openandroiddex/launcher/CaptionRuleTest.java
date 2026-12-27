package com.ccrstech.openandroiddex.launcher;

/**
 * Drives the REAL {@link CaptionRule} — the same file the app compiles — through every
 * state a task can be in on the phone, as a SEQUENCE of passes rather than one call, so
 * that the strips and releases it issues are checked in order.
 *
 * <p>This exists because the last three rounds of caption work each shipped a fix that
 * looked right in the diff and was wrong on the phone, and because the one trap this
 * release was a commit away from shipping — measuring a task that still carries OUR
 * app-bounds override, and believing the answer — cannot be seen in a code review but
 * fails immediately here.
 *
 * <p>Plain Java on purpose (no JUnit, no Android): {@code tools/rule-test.sh} compiles
 * this file with {@code javac} and runs it, so it can be checked without Gradle, without
 * a device and without the SDK.
 */

public final class CaptionRuleTest {

    static int fails = 0;

    static void expect(String what, boolean ok, String detail) {
        System.out.println((ok ? "ok   " : "FAIL ") + what + (detail.isEmpty() ? "" : "   " + detail));
        if (!ok) fails++;
    }

    /** A task on the phone: bounds and app bounds, plus what we did to it. */
    static final class W {
        int top = 100, appTop = 100;        // absolute px
        Integer measured;                   // cache: null = never measured
        boolean weStripped;                 // did WE ask for the inset in force?
        boolean animating;
        /** A platform caption SEEN as a window — the One UI / pre-14 form. */
        int seenPx;
        /** Passes in a row with nothing reserved and no caption seen. */
        int quiet;

        CaptionRule.Plan pass() {
            CaptionRule.Plan p = CaptionRule.decide(top, appTop, measured, weStripped, 80, animating, seenPx, quiet);
            if (p.remember) measured = p.platformPx;
            if (p.unstrip) {                    // the daemon applies it: the app bounds go back
                appTop = top;                   // to the platform's own inset next pass
                weStripped = false;
            }
            if (p.strip) {
                appTop = top + p.barPx;         // our override is now what WMS reports
                weStripped = true;
            }
            return p;
        }
    }

    public static void main(String[] a) {
        // 1. A phone whose platform draws a 48 px caption, task untouched.
        W w = new W();
        w.appTop = 148;                          // the platform already inset it by 48
        CaptionRule.Plan p = w.pass();
        expect("platform caption 48px -> bar is exactly 48px", p.barPx == 48, "barPx=" + p.barPx);
        expect("platform caption 48px -> we reserve nothing", !p.strip, "strip=" + p.strip);
        expect("platform caption 48px -> measured and remembered", p.remember && w.measured == 48, "");

        // 2. Same phone, later pass: stable, nothing issued.
        p = w.pass();
        expect("second pass -> no strip, no unstrip",
                !p.strip && !p.unstrip && p.barPx == 48, "barPx=" + p.barPx);

        // 3. A phone whose platform draws NO caption: we make the strip once.
        W n = new W();
        p = n.pass();
        expect("no platform caption -> we reserve 40dp (80px)", p.strip && p.barPx == 80, "");
        expect("no platform caption -> remembered as zero", p.remember && n.measured == 0, "");
        p = n.pass();
        expect("second pass -> already reserved, nothing issued", !p.strip && !p.unstrip, "");

        // 4. THE TRAP: a task carrying OUR strip, never measured (e.g. this build's
        //    first pass after an upgrade). Its 80 px inset must NOT be read as the
        //    platform's caption.
        W t = new W();
        t.appTop = 180;                          // +80: could be ours, could be the platform's
        t.weStripped = true;
        p = t.pass();
        expect("our own strip is released, not believed",
                p.unstrip && !p.remember, "unstrip=" + p.unstrip + " remember=" + p.remember);
        expect("window stays covered while it is re-measured", p.barPx == 80, "barPx=" + p.barPx);
        // next pass: the platform's truth, which on this phone is a 48 px caption
        t.appTop = 148;
        p = t.pass();
        expect("after release the truth is read: 48px", p.remember && p.barPx == 48, "barPx=" + p.barPx);

        // 5. The same upgrade on a phone with NO platform caption: release, then make
        //    our own strip again — and settle.
        W u = new W();
        u.appTop = 180;
        u.weStripped = true;
        p = u.pass();
        expect("stale strip released", p.unstrip, "");
        u.appTop = u.top;                        // the platform insets nothing
        p = u.pass();
        expect("then measured as zero and re-reserved", p.remember && p.strip && u.measured == 0, "");
        p = u.pass();
        expect("and settles with no further traffic", !p.strip && !p.unstrip, "");

        // 6. A window that moves: our strip is no longer aligned, the platform's inset
        //    (48) is what WMS reports for the new rect.
        W m = new W();
        m.appTop = 148;
        m.pass();
        m.top = 400;
        m.appTop = 448;
        p = m.pass();
        expect("moved window with a platform caption -> still 48, nothing issued",
                p.barPx == 48 && !p.strip, "barPx=" + p.barPx);

        // 7. A collapse animation: never re-inset a rect that is being dragged.
        W an = new W();
        an.animating = true;
        p = an.pass();
        expect("animating -> we do not reserve", !p.strip, "");
        expect("animating -> the bar still has a height", p.barPx == 80, "barPx=" + p.barPx);

        // 8. Nothing is ever zero-height: a bar of 0 px is no bar at all.
        W z = new W();
        z.appTop = z.top;
        z.animating = true;
        p = z.pass();
        expect("bar height is never 0", p.barPx >= 1, "barPx=" + p.barPx);

        // ── the storm: a release only when there IS something to release ────
        // `now != measured` is true forever on a caption-window display, where nothing
        // is ever reserved — one daemon command every pass, 60 ms apart, all session.
        W s1 = new W();
        s1.appTop = s1.top + 80;                 // our strip, measured as a caption of 80
        CaptionRule.Plan first = s1.pass();
        s1.appTop = s1.top;                      // released: nothing reserved now
        s1.measured = 80;                        // and the old height is remembered
        CaptionRule.Plan second = s1.pass();
        expect("nothing reserved and a remembered height -> NO release is sent",
                !second.unstrip, "unstrip=" + second.unstrip);
        CaptionRule.Plan third = s1.pass();
        expect("and it stays quiet on the pass after that", !third.unstrip, "");

        // ── the stale height: a caption that is gone must stop being believed ──
        // The real case: the platform captioned this window at 48 px, then stopped
        // (the window was re-launched fullscreen, or the shell changed its mind).
        // Nothing is reserved now and nothing is seen, and the remembered 48 must not
        // keep a 48 px bar standing over the content for the rest of the session.
        W stale = new W();
        stale.measured = 48;                     // remembered from when it did caption
        for (int i = 0; i < CaptionRule.FORGET_AFTER - 1; i++) stale.pass();
        expect("a remembered height survives the quiet passes before the limit",
                stale.measured != null && stale.measured == 48, "measured=" + stale.measured);
        stale.quiet = CaptionRule.FORGET_AFTER;  // the reconcile counts, the rule is told
        CaptionRule.Plan forgot = stale.pass();
        expect("at the limit the rule stops trusting it and measures again",
                forgot.remember && forgot.platformPx == 0,
                "remember=" + forgot.remember + " platformPx=" + forgot.platformPx);

        // ── the caption that reserves NOTHING: a window inside the task ─────
        // One UI and every build before Android 14 draw the caption as a window at the
        // top of the task and publish no app-bounds inset. `now` is 0 there, so keying
        // the decision on the inset alone reports "no caption" while the platform's own
        // close and maximise are plainly on screen.
        W win = new W();
        win.seenPx = 72;
        p = win.pass();
        expect("a caption SEEN as a window -> bar is exactly its height", p.barPx == 72, "barPx=" + p.barPx);
        expect("a caption SEEN as a window -> we reserve nothing of our own", !p.strip, "");
        expect("a caption SEEN as a window -> recorded as the platform's", win.measured == 72, "");

        W winStripped = new W();
        winStripped.appTop = winStripped.top + 80;   // our strip, from an older pass
        winStripped.weStripped = true;
        winStripped.seenPx = 72;
        p = winStripped.pass();
        expect("a caption SEEN as a window releases our strip", p.unstrip, "");

        // ── who draws a bar, and why ────────────────────────────────────────
        // The accessibility bar lives inside a host window's surface tree; the platform's
        // caption is above the app's. On a captoned task that renderer cannot win, so
        // the overlay must be chosen — even when the service is perfectly healthy.
        expect("a captoned window is drawn by the overlay, service healthy or not",
                CaptionRule.owner(48, true, false, false) == CaptionRule.OVERLAY, "");
        expect("a captoned window is drawn by the overlay, service stalled",
                CaptionRule.owner(48, true, true, false) == CaptionRule.OVERLAY, "");
        expect("no platform caption + healthy service -> accessibility bar",
                CaptionRule.owner(0, true, false, false) == CaptionRule.ACCESSIBILITY, "");
        expect("no platform caption + stalled service -> overlay takes over",
                CaptionRule.owner(0, true, true, false) == CaptionRule.OVERLAY, "");
        expect("no platform caption + dead service -> overlay",
                CaptionRule.owner(0, false, false, false) == CaptionRule.OVERLAY, "");
        expect("a caption hidden behind a higher window is not covered",
                CaptionRule.owner(48, true, false, true) == CaptionRule.NONE, "");
        expect("no second bar: a covered window gets nothing, not the service's bar",
                CaptionRule.owner(0, true, false, true) == CaptionRule.NONE, "");

        // ── where the bar goes: the shape of the platform's caption ──────────
        //
        // INSET: WM Shell, Android 14+. The caption is inside the task and the app's
        // surface is pushed down, so the strip to cover starts at the task's top.
        expect("inset caption: bar sits on the task's top",
                CaptionRule.barTop(300, CaptionRule.captionShape(48, 0, false), 48) == 300, "");
        expect("inset caption: shape is INSET", CaptionRule.captionShape(48, 0, false) == CaptionRule.CAPTION_INSET, "");

        // WINDOW: One UI and everything before 14. The caption is a separate window ABOVE
        // the task's frame. Drawing at the top is the "two caption bars" bug — ours lands
        // under the platform's and covers the app's first rows.
        expect("window caption: bar sits ABOVE the task's top",
                CaptionRule.barTop(300, CaptionRule.captionShape(0, 48, true), 48) == 252, "");
        expect("window caption: shape is WINDOW", CaptionRule.captionShape(0, 48, true) == CaptionRule.CAPTION_WINDOW, "");

        // Seen, and the content did move down: that is an inset measured the other way,
        // not a window — covering above the frame there would eat the window's own edge.
        expect("a caption that moved the content is an INSET however it was measured",
                CaptionRule.captionShape(0, 48, false) == CaptionRule.CAPTION_INSET
                        && CaptionRule.barTop(300, CaptionRule.captionShape(0, 48, false), 48) == 300, "");

        // No caption at all: the bar is ours, at the task's top.
        expect("no caption: the bar stays on the task's top",
                CaptionRule.captionShape(0, 0, true) == CaptionRule.CAPTION_NONE
                        && CaptionRule.barTop(300, CaptionRule.CAPTION_NONE, 0) == 300, "");

        // Both measured: the inset is decisive, and the taller of the two is covered.
        expect("both measured: inset wins and the taller height is used",
                CaptionRule.captionShape(48, 40, true) == CaptionRule.CAPTION_INSET
                        && CaptionRule.captionPx(48, 40) == 48, "");

        // ── a phone that draws no caption: our own strip must settle, and stay ──
        //
        // The two renderers, pass by pass, on one window. Our strip read back as the
        // platform's caption made the service release it and hand the window over, then
        // measure nothing and take it back: the bar changed hands for as long as it was open.
        int inset = 0, strips = 0, releases = 0, handovers = 0, owner = -1;
        boolean ours = false;
        Integer known = null;
        for (int pass = 0; pass < 100; pass++) {
            int got = CaptionRule.reserved(inset, true);
            int px = CaptionRule.captionPx(CaptionRule.platformInset(got, ours), 0);
            int now = CaptionRule.owner(px, true, false, false);
            if (owner != -1 && now != owner) handovers++;
            owner = now;
            CaptionRule.Plan plan = CaptionRule.decide(300, 300 + got, known, ours, 80, false, px, 0);
            if (plan.remember) known = plan.platformPx;
            if (plan.unstrip) { inset = 0; ours = false; releases++; }
            if (plan.strip) { inset = plan.barPx; ours = true; strips++; }
        }
        expect("no platform caption: one strip, never released, one renderer throughout",
                strips == 1 && releases == 0 && handovers == 0
                        && owner == CaptionRule.ACCESSIBILITY,
                "strips=" + strips + " releases=" + releases + " handovers=" + handovers);

        expect("an override left behind by a move is not a caption",
                CaptionRule.reserved(140, false) == 0 && CaptionRule.reserved(-60, false) == 0
                        && CaptionRule.reserved(80, true) == 80, "");
        expect("the platform's own inset still is one",
                CaptionRule.platformInset(CaptionRule.reserved(48, true), false) == 48, "");

        // ── our own bars are never the platform's caption ────────────────────
        expect("our display-level bar is ours even with no title",
                CaptionRule.isOurs(true, null), "");
        expect("the overlay renderer's bar is ours by its title",
                CaptionRule.isOurs(false, CaptionRule.OUR_TITLE), "");
        expect("a caption the phone draws is not",
                !CaptionRule.isOurs(false, null) && !CaptionRule.isOurs(false, "Edge"), "");

        // One window with nothing to host on, as both renderers see it. `floating` is the
        // service's display-level bar, `overlay` the other renderer's. Never both for long,
        // never neither, and no changing hands.
        for (boolean floats : new boolean[]{true, false}) {
            boolean floating = false, overlay = false;
            int both = 0, bare = 0, changes = 0;
            for (int pass = 0; pass < 200; pass++) {
                long ms = pass * 250L;
                if (floats && ms > 1500) floating = true;
                int seen = floating && !CaptionRule.isOurs(true, "dex-caption") ? 40 : 0;
                boolean want = CaptionRule.owner(seen, true,
                        CaptionRule.stalled(floating, overlay, floating || overlay ? 0 : ms),
                        false) == CaptionRule.OVERLAY;
                if (want != overlay) changes++;
                overlay = want;
                if (floating && overlay) both++;
                if (ms > 4500 && !floating && !overlay) bare++;
            }
            expect(floats ? "no host: the service's bar is the only one"
                            : "no host and no bar of the service's: the overlay's stays up",
                    both == 0 && bare == 0 && changes == (floats ? 0 : 1),
                    "both=" + both + " bare=" + bare + " changes=" + changes);
        }

        // ── a minimise is not undone by the poll that beats it ───────────────
        expect("minimised: still visible before the hide lands is not a restore",
                !CaptionRule.cameBack(true, false, 250), "");
        expect("minimised: hidden is not a restore", !CaptionRule.cameBack(false, true, 9_000), "");
        expect("minimised: visible again after it landed is",
                CaptionRule.cameBack(true, true, 300), "");
        expect("minimised: a hide that never lands is given up on",
                CaptionRule.cameBack(true, false, CaptionRule.HIDE_GRACE_MS + 1), "");

        System.out.println();
        System.out.println(fails == 0 ? "ALL RULE CASES PASS" : fails + " CASE(S) FAILED");
        System.exit(fails == 0 ? 0 : 1);
    }
}
