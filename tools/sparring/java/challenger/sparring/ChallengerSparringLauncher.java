package challenger.sparring;

import java.lang.reflect.Field;

/** Loopback-pipe workaround for this test machine (same as challenger.Launcher). */
public final class ChallengerSparringLauncher {
    private ChallengerSparringLauncher() {}

    public static void forceTcpLoopbackPipes() {
        try {
            Class<?> pipe = Class.forName("sun.nio.ch.PipeImpl");
            Field f = pipe.getDeclaredField("noUnixDomainSockets");
            f.setAccessible(true);
            f.setBoolean(null, true);
        } catch (Throwable ignored) {
        }
    }
}
