//Dump 4CC immediates, .ase string refs, RTTI names and pointer tables.
//@category Analysis
import ghidra.app.script.GhidraScript;
import ghidra.program.model.address.*;
import ghidra.program.model.listing.*;
import ghidra.program.model.mem.*;
import ghidra.program.model.symbol.*;
import ghidra.program.model.data.*;
import ghidra.program.model.scalar.Scalar;
import java.io.*;
import java.util.*;

public class JimmyProbe extends GhidraScript {

    PrintWriter out;

    String funcAt(Address a) {
        Function f = getFunctionContaining(a);
        if (f == null) return "-";
        return f.getName(true) + "@" + f.getEntryPoint();
    }

    @Override
    public void run() throws Exception {
        String[] args = getScriptArgs();
        String outPath = args.length > 0 ? args[0] : "jimmyprobe.txt";
        out = new PrintWriter(new BufferedWriter(new FileWriter(outPath)));
        Program p = currentProgram;
        Memory mem = p.getMemory();
        Listing listing = p.getListing();

        out.println("=== PROGRAM " + p.getName() + " imagebase=" + p.getImageBase());
        for (MemoryBlock b : mem.getBlocks()) {
            out.println("BLOCK " + b.getName() + " " + b.getStart() + "-" + b.getEnd() +
                " size=" + b.getSize() + " r=" + b.isRead() + " w=" + b.isWrite() + " x=" + b.isExecute());
        }

        // ---------- 1. all defined strings ----------
        out.println("\n=== STRINGS ===");
        Map<String, Address> strAddr = new HashMap<>();
        List<Data> strs = new ArrayList<>();
        DataIterator di = listing.getDefinedData(true);
        int nstr = 0;
        while (di.hasNext()) {
            Data d = di.next();
            DataType dt = d.getDataType();
            if (!(dt instanceof StringDataType || dt instanceof TerminatedStringDataType ||
                  dt instanceof UnicodeDataType || "string".equalsIgnoreCase(dt.getName()))) continue;
            Object v = d.getValue();
            if (v == null) continue;
            String s = v.toString();
            strs.add(d);
            strAddr.putIfAbsent(s, d.getAddress());
            nstr++;
        }
        out.println("total defined strings: " + nstr);

        // ---------- 2. strings of interest ----------
        out.println("\n=== ASE / MESH-ISH STRINGS (with xrefs and containing func) ===");
        for (Data d : strs) {
            String s = d.getValue().toString();
            String ls = s.toLowerCase();
            if (!(ls.endsWith(".ase") || ls.contains(".ase") || ls.contains("ase\\") ||
                  ls.contains("ase/") || ls.endsWith(".png") || ls.endsWith(".omt") ||
                  ls.endsWith(".bmp") || ls.endsWith(".gam") || ls.endsWith(".tsk"))) continue;
            StringBuilder sb = new StringBuilder();
            sb.append(d.getAddress()).append("  \"").append(s).append("\"");
            ReferenceIterator ri = p.getReferenceManager().getReferencesTo(d.getAddress());
            int n = 0;
            while (ri.hasNext() && n < 8) {
                Reference r = ri.next();
                sb.append("  <- ").append(r.getFromAddress()).append(" [").append(funcAt(r.getFromAddress())).append("]");
                n++;
            }
            if (n == 0) sb.append("  <- (no xref)");
            out.println(sb);
        }

        // ---------- 3. RTTI / mangled class names ----------
        out.println("\n=== RTTI TYPE DESCRIPTOR NAMES (.?AV...) ===");
        for (Data d : strs) {
            String s = d.getValue().toString();
            if (s.startsWith(".?A")) out.println(d.getAddress() + "  " + s);
        }

        out.println("\n=== STRINGS LOOKING LIKE CLASS NAMES (C3D*/C*) ===");
        for (Data d : strs) {
            String s = d.getValue().toString();
            if (s.matches("C3D[A-Za-z0-9_]{2,}") || s.matches("[Cc]3[Dd][A-Za-z0-9_]{2,}"))
                out.println(d.getAddress() + "  " + s);
        }

        // ---------- 4. four-char-code immediates ----------
        String codes = "3PAT,3PIC,3NEU,3AIT,3TRE,3CAM,3MCA,3SOU,STRT,3ROK,LOAD,3RED,3BUT,3CON,3ARR," +
            "3LIO,3DOR,3JIM,3ROC,3BAL,3SOL,3LEA,3CHK,3TAR,3PHO,3OMT,3TUR,3STE,3SPR,3EYE,3FIS,3GUA," +
            "3STA,3YSH,3YCA,3HUM,3CAR,3RCK,3GEY,3TRO,3LAS,3MUS,3SWI,3SWN,3AIO,3FUE,3ANI,3SCD,3TRC," +
            "3CIN,3FAN,3GIR,3SUV,3TES,3SHE,3DAI,3FLE,3SPA,3SBU,3NIC,3FOW,3LIB,3BEN,3SPH,3TEL,3LIG," +
            "3FER,3SUM,3PEN,3MOM,3HYD,3SPY,3FLA,3DIN,3KIT,3ULT,3CUB,3HUG,3DIG,3SAI,3MER,TRIG,3OCT," +
            "3PIR,3TRA,3SM1,3SCR,3DUD,3TOL,3CML,3TRI,3HOO,3SPW";
        out.println("\n=== 4CC OCCURRENCES (bytes, both endians) ===");
        for (String c : codes.split(",")) {
            byte[] be = c.getBytes("ASCII");
            byte[] le = new byte[]{be[3], be[2], be[1], be[0]};
            for (int k = 0; k < 2; k++) {
                byte[] pat = (k == 0) ? be : le;
                Address a = mem.getMinAddress();
                int hits = 0;
                while (a != null && hits < 24) {
                    Address f = mem.findBytes(a, pat, null, true, monitor);
                    if (f == null) break;
                    StringBuilder sb = new StringBuilder();
                    sb.append("4CC ").append(c).append(" ").append(k == 0 ? "BE" : "LE")
                      .append(" @").append(f).append(" func=").append(funcAt(f));
                    Instruction ins = listing.getInstructionContaining(f);
                    if (ins != null) sb.append(" INSN{").append(ins).append("}");
                    else {
                        Data dd = listing.getDataContaining(f);
                        sb.append(" DATA{").append(dd == null ? "undef" : dd.toString()).append("}");
                        ReferenceIterator ri = p.getReferenceManager().getReferencesTo(f);
                        int n = 0;
                        while (ri.hasNext() && n < 4) { Reference r = ri.next();
                            sb.append(" <-").append(r.getFromAddress()).append("[").append(funcAt(r.getFromAddress())).append("]"); n++; }
                    }
                    out.println(sb);
                    hits++;
                    a = f.add(1);
                }
            }
        }

        // ---------- 5. immediate operands equal to 4CC in instructions ----------
        out.println("\n=== 4CC AS INSTRUCTION IMMEDIATE (scalar scan) ===");
        Set<Long> want = new HashSet<>();
        Map<Long, String> wantName = new HashMap<>();
        for (String c : codes.split(",")) {
            byte[] b = c.getBytes("ASCII");
            long be = ((b[0] & 0xFFL) << 24) | ((b[1] & 0xFFL) << 16) | ((b[2] & 0xFFL) << 8) | (b[3] & 0xFFL);
            long le = ((b[3] & 0xFFL) << 24) | ((b[2] & 0xFFL) << 16) | ((b[1] & 0xFFL) << 8) | (b[0] & 0xFFL);
            want.add(be); wantName.put(be, c + ".BE");
            want.add(le); wantName.put(le, c + ".LE");
        }
        InstructionIterator ii = listing.getInstructions(true);
        while (ii.hasNext()) {
            Instruction ins = ii.next();
            for (int oi = 0; oi < ins.getNumOperands(); oi++) {
                Object[] objs = ins.getOpObjects(oi);
                for (Object o : objs) {
                    if (o instanceof Scalar) {
                        long v = ((Scalar) o).getUnsignedValue();
                        if (want.contains(v)) {
                            out.println("IMM " + wantName.get(v) + " @" + ins.getAddress() +
                                " func=" + funcAt(ins.getAddress()) + " : " + ins);
                        }
                    }
                }
            }
        }

        // ---------- 6. pointer tables into string space ----------
        out.println("\n=== POINTER RUNS TO STRINGS (>=4 consecutive) ===");
        TreeSet<Long> sset = new TreeSet<>();
        Map<Long, String> smap = new HashMap<>();
        for (Data d : strs) { long o = d.getAddress().getOffset(); sset.add(o); smap.put(o, d.getValue().toString()); }
        for (MemoryBlock b : mem.getBlocks()) {
            if (b.isExecute() || !b.isInitialized()) continue;
            long start = b.getStart().getOffset(), end = b.getEnd().getOffset() - 3;
            List<Long> run = new ArrayList<>();
            long runStart = 0;
            for (long a = start; a <= end; a += 4) {
                long v;
                try { v = mem.getInt(toAddr(a)) & 0xFFFFFFFFL; } catch (Exception e) { break; }
                if (sset.contains(v)) {
                    if (run.isEmpty()) runStart = a;
                    run.add(v);
                } else {
                    if (run.size() >= 4) {
                        out.println("PTRTABLE @" + toAddr(runStart) + " count=" + run.size());
                        for (int i = 0; i < run.size(); i++)
                            out.println("   [" + i + "] " + toAddr(runStart + 4L * i) + " -> " +
                                toAddr(run.get(i)) + "  \"" + smap.get(run.get(i)) + "\"");
                    }
                    run.clear();
                }
            }
            if (run.size() >= 4) {
                out.println("PTRTABLE @" + toAddr(runStart) + " count=" + run.size());
                for (int i = 0; i < run.size(); i++)
                    out.println("   [" + i + "] " + toAddr(runStart + 4L * i) + " -> " +
                        toAddr(run.get(i)) + "  \"" + smap.get(run.get(i)) + "\"");
            }
        }

        out.println("\n=== DONE ===");
        out.close();
    }
}
