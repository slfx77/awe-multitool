//Full string->function xref dump plus per-function 4CC immediates and vftable writes.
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

public class JimmyProbe2 extends GhidraScript {
    @Override
    public void run() throws Exception {
        String[] args = getScriptArgs();
        PrintWriter out = new PrintWriter(new BufferedWriter(new FileWriter(args[0])));
        Program p = currentProgram;
        Listing listing = p.getListing();
        ReferenceManager rm = p.getReferenceManager();

        // every defined string -> referencing function entries
        out.println("=== STRXREF ===");
        DataIterator di = listing.getDefinedData(true);
        while (di.hasNext()) {
            Data d = di.next();
            DataType dt = d.getDataType();
            if (!(dt instanceof StringDataType || dt instanceof TerminatedStringDataType ||
                  "string".equalsIgnoreCase(dt.getName()))) continue;
            Object v = d.getValue();
            if (v == null) continue;
            String s = v.toString().replace("\n", "\\n").replace("\r", "\\r").replace("\t", "\\t");
            StringBuilder sb = new StringBuilder();
            sb.append(d.getAddress()).append("\t").append(s).append("\t");
            ReferenceIterator ri = rm.getReferencesTo(d.getAddress());
            TreeSet<String> fns = new TreeSet<>();
            while (ri.hasNext()) {
                Reference r = ri.next();
                Function f = getFunctionContaining(r.getFromAddress());
                fns.add(f == null ? ("~" + r.getFromAddress()) : f.getEntryPoint().toString());
            }
            sb.append(String.join(",", fns));
            out.println(sb);
        }

        // every function -> its 4CC-looking immediates (printable 4 bytes, first char '3' or upper)
        out.println("=== FUNCIMM ===");
        FunctionIterator fi = p.getFunctionManager().getFunctions(true);
        while (fi.hasNext()) {
            Function f = fi.next();
            TreeSet<String> imms = new TreeSet<>();
            InstructionIterator ii = listing.getInstructions(f.getBody(), true);
            while (ii.hasNext()) {
                Instruction ins = ii.next();
                for (int oi = 0; oi < ins.getNumOperands(); oi++)
                    for (Object o : ins.getOpObjects(oi))
                        if (o instanceof Scalar) {
                            long v = ((Scalar) o).getUnsignedValue();
                            if (v < 0x20202020L || v > 0x7e7e7e7eL) continue;
                            char[] c = new char[4];
                            boolean ok = true;
                            for (int k = 0; k < 4; k++) {
                                c[k] = (char) ((v >> (8 * (3 - k))) & 0xFF);
                                if (c[k] < 0x20 || c[k] > 0x7e) ok = false;
                            }
                            if (ok) imms.add(new String(c) + "@" + ins.getAddress() + "{" + ins.getMnemonicString() + "}");
                        }
            }
            if (!imms.isEmpty())
                out.println(f.getEntryPoint() + "\t" + f.getName() + "\t" + String.join(" ", imms));
        }

        // vftable-ish: data in rdata/data referenced as pointer arrays of code
        out.println("=== SYMBOLS (non-default) ===");
        SymbolIterator si = p.getSymbolTable().getAllSymbols(true);
        while (si.hasNext()) {
            Symbol s = si.next();
            String n = s.getName();
            if (n.startsWith("FUN_") || n.startsWith("DAT_") || n.startsWith("LAB_") ||
                n.startsWith("SUB_") || n.startsWith("s_") || n.startsWith("u_") ||
                n.startsWith("caseD") || n.startsWith("switchD")) continue;
            out.println(s.getAddress() + "\t" + s.getName(true) + "\t" + s.getSymbolType());
        }
        out.println("=== END ===");
        out.close();
    }
}
