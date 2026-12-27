package com.ccrstech.openandroiddex.launcher;

import android.os.Handler;
import android.os.HandlerThread;
import android.os.Looper;

import java.io.BufferedReader;
import java.io.InputStreamReader;
import java.io.PrintWriter;
import java.net.InetSocketAddress;
import java.net.Socket;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.List;

/**
 * Transport to the shell-uid daemon (openandroiddex-wmd) over loopback TCP.
 *
 * Pure mechanism: socket lifecycle and line I/O, nothing else. All policy lives in the
 * caller. Every call blocks, so nothing here may run on the UI thread — use
 * {@link #post} for that.
 *
 * Requires android.permission.INTERNET: without it an app cannot create any socket,
 * including one to 127.0.0.1.
 */
final class WmClient {

    private static final String HOST = "127.0.0.1";
    private static final int PORT = 7191;
    private static final int CONNECT_TIMEOUT_MS = 400;
    private static final int READ_TIMEOUT_MS = 1500;

    /** One root task as reported by the daemon's LIST, topmost first. */
    static final class Task {
        int index;
        int taskId;
        int displayId;
        int windowingMode;
        boolean visible;
        int left, top, right, bottom;
        int appLeft, appTop, appRight, appBottom;
        String pkg = "";
        String activity = "";
        /** The inset on this task is a strip WE reserved — see {@link WmClient#strips}. */
        boolean ourStrip;

        boolean isFreeform() {
            return windowingMode == 5;
        }

        /**
         * True when the reserved strip is exactly {@code px} tall AND still aligned to the
         * task.
         *
         * Checking only {@code appTop > top} is not enough: the app-bounds override is set
         * once and does NOT follow the task when it moves, so a dragged window keeps a
         * stale override and its content ends up offset from its own frame. Comparing the
         * full rect makes a moved task look un-stripped, so the reconcile re-applies it.
         */
        boolean hasStrip(int px) {
            return appLeft == left && appRight == right && appBottom == bottom
                    && appTop == top + px;
        }

        /**
         * How tall the platform's own caption is on this window, in px — measured from
         * the inset WMS publishes, never guessed.
         *
         * <p>WHY THIS EXISTS. Since Android 14 a caption is not a window. Shell draws it
         * as a surface child of the task ({@code TASK_CHILD_LAYER_WINDOW_DECORATIONS})
         * and publishes a {@code captionBar} inset, which WMS turns into
         * {@code appBounds.top > bounds.top}. That difference is the only honest answer
         * to "how much room do I have", because the room is ALREADY RESERVED by the
         * platform: shell pushes the app's surface down by exactly this much before we
         * are ever consulted.
         *
         * <p>Which means a strip of our own on top of it insets the app TWICE. The
         * window's content drops by the sum, the top of it hides under the platform's
         * caption, and the part of the task the content no longer fills stays empty and
         * black — "app er upore uthe jawa, niche kalo jaiga". And a bar built to a size
         * that is not this one leaves the sliver it does not cover showing the
         * platform's buttons under ours — "double caption bar, old + new". Both come
         * from the same missing measurement; this method is that measurement.
         *
         * <p>Zero means the platform is drawing no caption on this task at all, and the
         * strip is ours to make.
         */
        int platformCaption() {
            return CaptionRule.platformInset(reserved(), ourStrip);
        }

        /**
         * What is reserved at the top of this task now, whoever asked for it; 0 when the
         * app bounds are not this rect's at all. An override left behind by a move is
         * absolute, so its distance from the task is how far the window travelled, not a
         * caption — read as one it drew a title bar a third of the window tall.
         */
        int reserved() {
            return CaptionRule.reserved(appTop - top, appLeft == left && appRight == right
                    && appBottom == bottom);
        }

        /** Whether the platform itself is already insetting this task for a caption. */
        boolean hasPlatformCaption() {
            return platformCaption() > 0;
        }
    }

    /**
     * Tasks whose strip this app reserved, whichever renderer did. An app-bounds override
     * replaces the inset WMS reports, so without this our own strip reads back as the
     * platform's caption: on a phone that draws none the service then released it, handed
     * the window to the other renderer, measured nothing, reserved it again — for ever.
     * Static because both renderers have a client of their own and share the windows.
     */
    private static final java.util.Set<Integer> strips =
            java.util.concurrent.ConcurrentHashMap.newKeySet();

    private final HandlerThread thread = new HandlerThread("wm-client");
    private final Handler io;
    private Socket socket;
    private BufferedReader in;
    private PrintWriter out;

    // ── the drag channel: own socket, newest frame wins ─────────────────────
    private final Object dragLock = new Object();
    private Socket dragSocket;
    private BufferedReader dragIn;
    private PrintWriter dragOut;
    private String dragCmd;
    private boolean dragBusy;

    WmClient() {
        thread.start();
        io = new Handler(thread.getLooper());
    }

    void post(Runnable r) {
        io.post(r);
    }

    void postDelayed(Runnable r, long delayMs) {
        io.postDelayed(r, delayMs);
    }

    void shutdown() {
        io.post(this::close);
        thread.quitSafely();
    }

    /** @return true if the daemon answered PING. Cheap enough to call on a poll. */
    boolean isUp() {
        String reply = request("PING");
        return reply != null && reply.startsWith("OK");
    }

    /**
     * The dead-man switch as the PC last armed it: {@code {ttlSeconds, settings chain}},
     * or null — not armed, or the daemon could not be reached.
     */
    String[] armed() {
        String reply = request("ARMED");
        if (reply == null || !reply.startsWith("OK ")) return null;
        String[] parts = reply.substring(3).split(" ", 2);
        return parts.length == 2 ? parts : null;
    }

    /**
     * Display id of the live desktop, or -1.
     *
     * Asked of the daemon rather than derived from accessibility windows: a freshly
     * created virtual display is not reliably enumerated there, and dead scrcpy sessions
     * leave virtual displays behind that look identical to the live one.
     */
    int desktopDisplay() {
        String reply = request("DESKTOP " + "com.ccrstech.openandroiddex.launcher");
        if (reply == null || !reply.startsWith("OK ")) return -1;
        try {
            return Integer.parseInt(reply.substring(3).trim());
        } catch (NumberFormatException e) {
            return -1;
        }
    }

    /**
     * The phone's own panel, on or off. False if the daemon could not be reached.
     *
     * Not the desktop's display: scrcpy gives that one a power state of its own, so it
     * keeps running at full speed while the panel is dark. The call belongs on the other
     * end of this socket because SurfaceControl takes a power mode only from the shell's
     * uid, which this app will never have — see the daemon's Screen.
     */
    boolean screen(boolean on) {
        return ok(request("SCREEN " + (on ? 1 : 0)));
    }

    /**
     * Root tasks on {@code displayId}, topmost first — or null if the daemon could not be
     * reached or the reply was truncated.
     *
     * Null and empty mean very different things and callers must not conflate them: empty
     * is "the display really has no tasks", null is "no information this time". A dropped
     * socket read as "nothing is open" would tear down every caption and un-pin every
     * minimised window, on a poll that runs several times a second.
     */
    List<Task> list(int displayId) {
        List<Task> tasks = new ArrayList<>();
        synchronized (this) {
            if (!connect()) return null;
            try {
                out.println("LIST " + displayId);
                String line;
                boolean sawEnd = false;
                while ((line = in.readLine()) != null) {
                    if ("END".equals(line)) { sawEnd = true; break; }
                    if (line.startsWith("ERR")) break;
                    Task t = parse(line);
                    if (t != null) tasks.add(t);
                }
                if (!sawEnd) {
                    close();              // EOF mid-list: the daemon went away
                    return null;
                }
            } catch (Exception e) {
                close();
                return null;
            }
        }
        return tasks;
    }

    /**
     * <pre>
     * idx  0     1  2  3       4    5       6   7 8 9 10  11 12 13 14  15  16
     *      TASK  ix id display mode actType vis l t r b   al at ar ab  pkg activity
     * </pre>
     * 17 tokens. Getting this off by one is silent and looks like nonsense data —
     * the window title renders as the app-bounds bottom coordinate.
     */
    private static Task parse(String line) {
        String[] p = line.split("\\s+");
        if (p.length < 17 || !"TASK".equals(p[0])) return null;
        try {
            Task t = new Task();
            t.index = Integer.parseInt(p[1]);
            t.taskId = Integer.parseInt(p[2]);
            t.displayId = Integer.parseInt(p[3]);
            t.windowingMode = Integer.parseInt(p[4]);
            t.visible = "1".equals(p[6]);
            t.left = Integer.parseInt(p[7]);
            t.top = Integer.parseInt(p[8]);
            t.right = Integer.parseInt(p[9]);
            t.bottom = Integer.parseInt(p[10]);
            t.appLeft = Integer.parseInt(p[11]);
            t.appTop = Integer.parseInt(p[12]);
            t.appRight = Integer.parseInt(p[13]);
            t.appBottom = Integer.parseInt(p[14]);
            t.pkg = p[15];
            t.activity = p[16];
            t.ourStrip = strips.contains(t.taskId);
            return t;
        } catch (NumberFormatException e) {
            return null;
        }
    }

    boolean strip(int displayId, int taskId, int px) {
        if (!ok(request("STRIP " + displayId + " " + taskId + " " + px))) return false;
        strips.add(taskId);
        return true;
    }

    boolean unstrip(int displayId, int taskId) {
        if (!ok(request("UNSTRIP " + displayId + " " + taskId))) return false;
        strips.remove(taskId);
        return true;
    }

    boolean move(int displayId, int taskId, int x, int y) {
        return ok(request("MOVE " + displayId + " " + taskId + " " + x + " " + y));
    }

    boolean bounds(int displayId, int taskId, int l, int t, int r, int b) {
        return ok(request("BOUNDS " + displayId + " " + taskId + " "
                + l + " " + t + " " + r + " " + b));
    }

    /**
     * One-shot maximise / restore / snap: set the task rect AND re-inset the caption strip
     * ({@code px} tall) in a single animated transition. Smoother than {@link #bounds} for a
     * user-driven resize, which BOUNDS leaves to jump and then re-strips a pass later.
     */
    boolean resize(int displayId, int taskId, int l, int t, int r, int b, int px) {
        return ok(request("RESIZE " + displayId + " " + taskId + " "
                + l + " " + t + " " + r + " " + b + " " + px));
    }

    /**
     * One frame of a resize gesture — latest wins, on a socket of its own.
     *
     * <p>Two things make this different from {@link #resize}, and both are about the
     * gesture feeling like the pointer rather than like a remote control:
     *
     * <ul>
     *   <li>{@code resize} is the ONE-SHOT path: the daemon animates the change, which is
     *       right for maximise/restore/snap and wrong for a drag, where a fresh animation
     *       per frame cancels the last one and the window trails the pointer. DRAG applies
     *       without a transition (the daemon says so where it handles it).</li>
     *   <li>The request/reply channel is also carrying the reconcile's poll. A frame that
     *       has to wait behind one is a frame the window never shows, and the queue grows
     *       while it does. So a drag frame replaces any frame not yet sent (the newest rect
     *       is the only one worth sending — the gesture has already moved on), and it
     *       travels on its own connection so a poll can never sit in front of it.</li>
     * </ul>
     */
    void drag(int displayId, int taskId, int l, int t, int r, int b, int px) {
        frame("DRAG " + displayId + " " + taskId + " " + l + " " + t + " "
                + r + " " + b + " " + px);
    }

    /**
     * One frame of a MOVE gesture — the same fast channel a resize uses.
     *
     * <p>Dragging a window by its title bar was already newest-wins, but it still shared
     * the request/reply connection with the reconcile's poll, so a poll in flight was a
     * frame the pointer had already outrun. Same fix as {@link #drag}: last rect wins,
     * own connection.
     */
    void moveFrame(int displayId, int taskId, int x, int y) {
        frame("MOVE " + displayId + " " + taskId + " " + x + " " + y);
    }

    /** Queue one gesture frame, replacing any frame not yet sent. */
    private void frame(String cmd) {
        synchronized (dragLock) {
            dragCmd = cmd;
            if (dragBusy) return;          // the frame in flight wins; this one is the latest
            dragBusy = true;
            io.post(this::pumpDrag);
        }
    }

    /** Send whatever the newest drag frame is, then stop — one pump at a time. */
    private void pumpDrag() {
        for (;;) {
            String cmd;
            synchronized (dragLock) {
                cmd = dragCmd;
                dragCmd = null;
                if (cmd == null) {
                    dragBusy = false;
                    return;
                }
            }
            try {
                if (dragOut == null) {
                    dragSocket = new Socket();
                    dragSocket.connect(new InetSocketAddress(HOST, PORT), CONNECT_TIMEOUT_MS);
                    dragSocket.setTcpNoDelay(true);
                    dragOut = new PrintWriter(dragSocket.getOutputStream(), true);
                    dragIn = new BufferedReader(
                            new InputStreamReader(dragSocket.getInputStream(),
                                    StandardCharsets.UTF_8));
                }
                dragOut.println(cmd);
                // The daemon answers every line; read it so the stream stays framed. The
                // answer is not acted on: the next frame supersedes this one either way.
                dragIn.readLine();
            } catch (Exception e) {
                closeDrag();               // the next frame reconnects
            }
        }
    }

    private void closeDrag() {
        try {
            if (dragIn != null) dragIn.close();
        } catch (Exception ignored) {
        }
        try {
            if (dragOut != null) dragOut.close();
        } catch (Exception ignored) {
        }
        try {
            if (dragSocket != null) dragSocket.close();
        } catch (Exception ignored) {
        }
        dragIn = null;
        dragOut = null;
        dragSocket = null;
    }

    boolean front(int displayId, int taskId) {
        return ok(request("FRONT " + displayId + " " + taskId));
    }

    /** Restack to the bottom. Not a minimise — see {@link #hide}. */
    boolean sendToBack(int displayId, int taskId) {
        return ok(request("BACK " + displayId + " " + taskId));
    }

    /**
     * Minimise: the task stays attached to the display, just not visible, so it can be
     * restored. Distinct from BACK, which only restacks — the fullscreen launcher then
     * occludes the task and the window manager stops it, which looks like a close.
     */
    boolean hide(int displayId, int taskId) {
        return ok(request("HIDE " + displayId + " " + taskId));
    }

    /**
     * {@link #hide}, or behind the desktop where the phone refuses to hide: the fullscreen
     * launcher covers it, and {@link #show} raises it again either way.
     */
    boolean putAway(int displayId, int taskId) {
        return hide(displayId, taskId) || sendToBack(displayId, taskId);
    }

    /** {@link #show}, back at the rect the window had before it was put away. */
    boolean show(int displayId, int taskId, int[] rect, int stripPx) {
        return ok(request("SHOW " + displayId + " " + taskId + " " + rect[0] + " " + rect[1]
                + " " + rect[2] + " " + rect[3] + " " + stripPx));
    }

    /** Un-minimise and raise. */
    boolean show(int displayId, int taskId) {
        return ok(request("SHOW " + displayId + " " + taskId));
    }

    boolean close(int taskId) {
        strips.remove(taskId);
        return ok(request("CLOSE " + taskId));
    }

    /**
     * Does task {@code taskId} still exist, anywhere on the phone — hidden or not?
     *
     * The list this service polls is one display's ROOT tasks, and a task hidden with
     * setHidden drops out of it on several phones the very pass after it is hidden. That
     * reading is "closed", which is how a minimised window left the taskbar; this is the
     * question that can tell the two apart. Null when the daemon is not answering, which
     * callers must treat as "unknown", never as "gone".
     */
    Boolean has(int taskId) {
        String reply = request("HAS " + taskId);
        if (!ok(reply)) return null;
        return reply.trim().endsWith("1");
    }

    /**
     * Allow (on) or refuse (off) the platform's own window decorations on a display.
     *
     * Returns what the display was set to BEFORE this call — {@code null} when the daemon
     * is away or the platform has no such switch. This is the call that removes the
     * phone's own title bar from the desktop's home and stops it insetting every app's
     * content a second time; see WmDaemon's DECORS.
     */
    Boolean decors(int displayId, Boolean on) {
        String reply = request("DECORS " + displayId + (on == null ? "" : " " + (on ? "1" : "0")));
        if (!ok(reply)) return null;
        String was = reply.substring(2).trim();
        if (was.isEmpty()) return null;
        return "1".equals(was);
    }

    /** What the platform's own decorations are set to on a display; null when unknown. */
    Boolean decors(int displayId) {
        return decors(displayId, null);
    }

    /**
     * Take the task out of a freeform window and fill {@code displayId} with it.
     *
     * The one task this is for is the desktop's own launcher: it must never be a
     * window, because a window is what wears the platform's minimize/maximize/close
     * strip. The display defaults to freeform, and {@code force_resizable_activities=1}
     * (which the desktop sets for its app windows) makes the launcher's own
     * {@code android:resizeableActivity="false"} irrelevant — so any start that does
     * not name a windowing mode puts it in a window. See WmDaemon's UNFLOAT.
     */
    boolean unfloat(int displayId, int taskId, int w, int h) {
        return ok(request("UNFLOAT " + displayId + " " + taskId + " " + w + " " + h));
    }

    /**
     * Hand a launcher -> PC request to the daemon, under the id RequestProvider already
     * gave it.
     *
     * The same row is queued in RequestProvider too. That is deliberate: this is the fast
     * channel and that is the one that still works with no daemon, and the PC reads both.
     * Passing ITS id rather than minting one is what keeps the PC's "skip anything at or
     * below the watermark" rule able to tell the two copies apart — otherwise every
     * taskbar press would execute twice.
     *
     * Blocking socket I/O: never call this from the main thread.
     */
    boolean reqPut(long id, String cmd, String arg) {
        return ok(request("REQPUT " + id + " " + cmd + " " + arg));
    }

    /**
     * Processor jiffies as {busy, total}, or null when the daemon is not there.
     *
     * Asked of the daemon rather than read directly because /proc/stat is
     * labelled proc_stat, which untrusted_app has not been allowed to read
     * since Android 9 — the daemon is shell (uid 2000) and can. Blocking
     * socket I/O: never call this from the main thread.
     */
    long[] cpuStat() {
        String reply = request("CPUSTAT");
        if (!ok(reply)) return null;
        String[] parts = reply.trim().split("\s+");
        if (parts.length < 3) return null;
        try {
            return new long[]{Long.parseLong(parts[1]), Long.parseLong(parts[2])};
        } catch (NumberFormatException e) {
            return null;
        }
    }

    /** One app's cost: resident bytes and cumulative processor jiffies. */
    static final class ProcCost {
        long rssBytes;
        long jiffies;
    }

    /**
     * Per-app cost for the packages named, plus the system's total jiffies
     * under the key {@link #TOTAL_KEY} so a percentage can be worked out
     * against the SAME scan. Null when the daemon is not there.
     *
     * Asked of the daemon because an app cannot enumerate other processes —
     * getRunningAppProcesses has returned only the caller's own since Android
     * 8. Blocking socket I/O: never call this from the main thread.
     */
    static final String TOTAL_KEY = " total";

    java.util.Map<String, ProcCost> procs(java.util.Collection<String> packages) {
        if (packages == null || packages.isEmpty()) return null;
        StringBuilder cmd = new StringBuilder("PROCS");
        for (String p : packages) cmd.append(' ').append(p);
        java.util.Map<String, ProcCost> costs = new java.util.HashMap<>();
        synchronized (this) {
            if (!connect()) return null;
            try {
                out.println(cmd.toString());
                String line;
                boolean sawEnd = false;
                while ((line = in.readLine()) != null) {
                    if ("END".equals(line)) { sawEnd = true; break; }
                    if (line.startsWith("ERR")) break;
                    String[] f = line.trim().split("\\s+");
                    try {
                        if (f.length >= 3 && "TOTAL".equals(f[0])) {
                            ProcCost total = new ProcCost();
                            total.jiffies = Long.parseLong(f[2]); // total, not busy
                            costs.put(TOTAL_KEY, total);
                        } else if (f.length >= 4 && "PROC".equals(f[0])) {
                            ProcCost c = new ProcCost();
                            c.rssBytes = Long.parseLong(f[2]) * 1024L;
                            c.jiffies = Long.parseLong(f[3]);
                            costs.put(f[1], c);
                        }
                    } catch (NumberFormatException ignored) {
                    }
                }
                if (!sawEnd) {
                    close();              // EOF mid-list: the daemon went away
                    return null;
                }
            } catch (Exception e) {
                close();
                return null;
            }
        }
        return costs;
    }

    /**
     * Route the phone's MEDIA audio to one of its own outputs — speaker, a
     * paired headset — addressed by AudioDeviceInfo type and address, the two
     * fields that name the same device in every process. An empty address is
     * sent as "-" so the line protocol keeps its token count.
     *
     * Only the daemon can do this: selecting a route is MODIFY_AUDIO_ROUTING,
     * which shell (uid 2000) holds and an app never will. False means the
     * daemon is gone, too old to know the verb, or the framework refused —
     * the caller falls back to opening the platform's own picker.
     */
    boolean audioRoute(int type, String address) {
        return ok(request("AUDIOROUTE SET " + type + " "
                + (address == null || address.isEmpty() ? "-" : address)));
    }

    /** Give the media route back to the framework's own choice. */
    boolean audioRouteClear() {
        return ok(request("AUDIOROUTE CLEAR"));
    }

    /**
     * Open an app on the desktop display, from a uid that is allowed to.
     *
     * The launcher's own {@code startActivity} is refused on an untrusted display —
     * see the daemon's LAUNCH case — and this is the way through. Called only after
     * that refusal, so a phone whose display is trusted never pays for it.
     */
    boolean launch(int displayId, String component) {
        return ok(request("LAUNCH " + displayId + " " + component));
    }

    /**
     * Put a task back into an ordinary, full-screen window — the phone's own
     * shape — and take the desktop's caption strip off it.
     *
     * <p>The mode change is the part that matters. Bounds alone (what
     * {@code CaptionService.releaseFreeformOnPhone} does) leaves the task
     * freeform: it fills the screen, but it keeps the freeform caption, the
     * resize affordances and, in the phone's task switcher, the look of a
     * window that does not belong. Setting the windowing mode to fullscreen is
     * what the platform's own task move would have done had the task been
     * created here instead of on the desktop.
     *
     * @return false when the daemon refused or did not answer
     */
    boolean nativeWindow(int displayId, int taskId, int w, int h) {
        return ok(request("NATIVE " + displayId + " " + taskId + " " + w + " " + h));
    }

    /**
     * Take a window that opened on the phone and put it on the desktop.
     *
     * The other half of a start this display refused to be named in: the activity is
     * allowed to land wherever the platform puts it, and the daemon then moves the task
     * across. Only MANAGE_ACTIVITY_TASKS is needed for that, which is why it works on
     * screens of ours that nothing is allowed to START on this display.
     *
     * Returns the id of the task it moved, 0 when there was nothing to move — the window
     * was already on the desktop, or never turned up — and -1 when the daemon did not
     * answer. "OK none" is an OK, so a yes/no here could not tell the first two apart.
     */
    /**
     * Put the desktop's own launcher back on {@code displayId}, through the daemon's HOME
     * verb (which is `am start` from uid 2000 — the only uid that may start an activity onto
     * an untrusted display).
     */
    boolean home(int displayId) {
        return ok(request("HOME " + displayId));
    }

    int reclaim(int displayId, String component) {
        String reply = request("RECLAIM " + displayId + " " + component);
        if (!ok(reply)) return -1;
        try {
            return Integer.parseInt(reply.substring(2).trim());
        } catch (NumberFormatException e) {
            return 0;
        }
    }

    // ── the phone's screen as the desktop's touchpad — see DesktopPointer ──

    /**
     * The touchpad's pointer is at ({@code x}, {@code y}) in {@code displayId}'s pixels
     * with {@code buttons} (MotionEvent.BUTTON_*) held; none held is a hover. The daemon
     * turns this into the events a real mouse makes.
     */
    boolean mouse(int displayId, int x, int y, int buttons) {
        return ok(request("MOUSE " + displayId + " " + x + " " + y + " " + buttons));
    }

    /** The wheel at (x, y), in notches — fractions of one, from a touchpad. Up and right are positive. */
    boolean wheel(int displayId, int x, int y, float h, float v) {
        return ok(request("WHEEL " + displayId + " " + x + " " + y + " "
                + notches(h) + " " + notches(v)));
    }

    /** The pointer has gone: anything it held is let go, and nothing shows as hovered. */
    boolean leave(int displayId) {
        return ok(request("LEAVE " + displayId));
    }

    /**
     * Have the daemon draw the pointer: {@code png} (base64) with its hot spot at
     * ({@code hotX}, {@code hotY}), shown with that spot at ({@code x}, {@code y}) and moved
     * by each {@link #mouse} after. For as long as this connection lasts — see
     * {@link #connections}.
     */
    boolean cursor(int displayId, int x, int y, int hotX, int hotY, String png) {
        return ok(request("CURSOR " + displayId + " " + x + " " + y + " "
                + hotX + " " + hotY + " " + png));
    }

    /** The daemon stops drawing the pointer. */
    boolean cursorGone(int displayId) {
        return ok(request("CURSOR " + displayId + " -"));
    }

    /**
     * How many times this client has connected. What the daemon keeps for a connection —
     * the pointer it draws — ends with it, so a new number means it must be sent again.
     */
    synchronized int connections() {
        return connections;
    }

    /** One key, pressed and let go, for whatever on {@code displayId} has the keyboard. */
    boolean key(int displayId, int keyCode) {
        return ok(request("KEY " + displayId + " " + keyCode));
    }

    /** Hand {@code displayId} the keyboard back, if the phone's own screen has taken it. */
    boolean focus(int displayId) {
        return ok(request("FOCUS " + displayId));
    }

    /**
     * The task in front of {@code displayId}, as {@code {taskId, package}} — taskId -1 for
     * none — or null when the daemon did not answer. What the touchpad watches the phone's
     * own screen by.
     */
    String[] top(int displayId) {
        String reply = request("TOP " + displayId);
        if (!ok(reply)) return null;
        String[] p = reply.trim().split("\\s+");
        return p.length >= 3 ? new String[]{p[1], p[2]} : null;
    }

    /**
     * The window list as the platform itself prints it, for diagnostics.
     *
     * <p>The daemon runs as shell, so {@code dumpsys window windows} is available to it and
     * to nothing else in this app. It answers the one question three releases guessed at:
     * WHO owns the title bar on a freeform window — a caption surface inside the task, a
     * window of the shell's, or ours. Returns every line up to the terminal {@code END},
     * or null when the daemon did not answer.
     */
    /**
     * The height of the platform's caption WINDOW on one task, px — 0 for none.
     *
     * <p>Asked of the daemon because it runs as shell and can read {@code dumpsys}; the
     * launcher cannot. This is the only measurement available when the accessibility
     * service is switched off, which is the normal state on Android 13+ for a sideloaded
     * app — and the state in which the overlay renderer used to guess a height and leave
     * the platform's own buttons showing underneath our bar.
     */
    int captionProbe(int displayId, int taskId) {
        String reply = request("CAPTION " + displayId + " " + taskId);
        if (!ok(reply)) return 0;
        String[] p = reply.trim().split("\\s+");
        try {
            return p.length >= 2 ? Math.max(0, Integer.parseInt(p[1])) : 0;
        } catch (NumberFormatException e) {
            return 0;
        }
    }

    java.util.List<String> windowsDump() {
        java.util.List<String> lines = new java.util.ArrayList<>();
        synchronized (this) {
            if (!connect()) return null;
            try {
                out.println("WINDOWS");
                String line;
                boolean sawEnd = false;
                while ((line = in.readLine()) != null) {
                    if ("END".equals(line)) { sawEnd = true; break; }
                    lines.add(line);
                }
                if (!sawEnd) {
                    close();              // EOF mid-list: the daemon went away
                    return null;
                }
            } catch (Exception e) {
                close();
                return null;
            }
        }
        return lines;
    }

    /**
     * "0.1250", never "0,1250": the daemon reads it with Float.parseFloat, and this
     * process formats in whatever language the desktop is set to (see DexLocale).
     */
    private static String notches(float v) {
        return String.format(java.util.Locale.ROOT, "%.4f", v);
    }

    private static boolean ok(String reply) {
        return reply != null && reply.startsWith("OK");
    }

    /**
     * One request, one reply, with a single reconnect retry.
     *
     * The retry is not belt-and-braces: Socket#isConnected() stays true for the life of
     * the object once it has ever connected, so a socket whose peer has gone away still
     * looks healthy. Writes then succeed into the void and readLine() returns null at
     * EOF rather than throwing — so without treating null as a dead connection, a daemon
     * restart wedges the client permanently.
     */
    private synchronized String request(String command) {
        String reply = attempt(command);
        // Not after a timeout. A daemon that is slow has the command and will run it, so
        // sending it again closes a second window, or launches an app twice.
        if (reply != null || timedOut) return reply;
        close();
        return attempt(command);
    }

    /** The last attempt was sent and got no answer in time: it may still run. */
    private boolean timedOut;

    private String attempt(String command) {
        timedOut = false;
        if (!connect()) return null;
        try {
            out.println(command);
            if (out.checkError()) {
                close();
                return null;
            }
            String reply = in.readLine();
            if (reply == null) close();     // EOF: peer is gone
            return reply;
        } catch (java.net.SocketTimeoutException e) {
            timedOut = true;
            close();
            return null;
        } catch (Exception e) {
            close();
            return null;
        }
    }

    /** Lazily (re)connects. A dead daemon just means every call returns null. */
    private boolean connect() {
        if (socket != null && socket.isConnected() && !socket.isClosed()) return true;
        close();
        try {
            Socket s = new Socket();
            s.connect(new InetSocketAddress(HOST, PORT), CONNECT_TIMEOUT_MS);
            s.setSoTimeout(READ_TIMEOUT_MS);
            s.setTcpNoDelay(true);
            socket = s;
            in = new BufferedReader(new InputStreamReader(s.getInputStream()));
            out = new PrintWriter(s.getOutputStream(), true);
            connections++;
            if (!everConnected) {
                everConnected = true;
                DexLog.step("wmd", "connected to the window daemon on " + HOST + ":" + PORT);
            }
            return true;
        } catch (Exception e) {
            close();
            // Once per outage, not once per call: a missing daemon means no
            // window chrome at all, and that is worth one line — but this runs
            // on every window operation.
            if (everConnected || !reportedFailure) {
                reportedFailure = true;
                everConnected = false;
                DexLog.warn("wmd", "window daemon unreachable on " + HOST + ":" + PORT
                        + " — no titlebars, no window control (" + e + ")");
            }
            return false;
        }
    }

    /**
     * Is the daemon reachable — cheap, and never opens a socket?
     *
     * <p>For the launcher's own status pill: asking "can I draw a window's
     * title bar" must not itself cost a connect attempt on every tick, so this
     * answers from what the last real call found. A client that has not been
     * used yet counts as reachable, so the pill appears only after a call has
     * actually failed, not before the first one.
     */
    synchronized boolean reachable() {
        return !reportedFailure;
    }

    /** Whether the last connect attempt got through, so outages are logged once. */
    private boolean everConnected;
    private boolean reportedFailure;
    /** Connections made so far. Guarded by this, as everything request() touches is. */
    private int connections;

    private void close() {
        try {
            if (socket != null) socket.close();
        } catch (Exception ignored) {
        }
        socket = null;
        in = null;
        out = null;
    }

    static boolean onMainThread() {
        return Looper.myLooper() == Looper.getMainLooper();
    }
}
