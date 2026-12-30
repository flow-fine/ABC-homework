package challenger;

import java.lang.reflect.Field;
import java.lang.reflect.Method;

/**
 * Launches an arbitrary main class after forcing the JDK NIO selector pipes to
 * use TCP loopback instead of AF_UNIX. On locked-down Windows machines AF_UNIX
 * connect can fail with "Invalid argument" and the JDK does not fall back.
 */
public final class Launcher {
    private Launcher() {}

    public static void forceTcpLoopbackPipes() {
        try {
            Class<?> pipe = Class.forName("sun.nio.ch.PipeImpl");
            Field f = pipe.getDeclaredField("noUnixDomainSockets");
            f.setAccessible(true);
            f.setBoolean(null, true);
        } catch (Throwable ignored) {
            // Older/newer JDKs may not have the field; nothing else to do.
        }
    }

    public static void main(String[] args) throws Exception {
        if (args.length == 0) {
            System.err.println("Usage: challenger.Launcher <mainClass> [args...]");
            System.exit(2);
        }
        forceTcpLoopbackPipes();
        Class<?> mainClass = Class.forName(args[0]);
        Method main = mainClass.getMethod("main", String[].class);
        String[] rest = new String[args.length - 1];
        System.arraycopy(args, 1, rest, 0, rest.length);
        main.invoke(null, (Object) rest);
    }
}
