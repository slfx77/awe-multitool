// Dump the Gen3 NPCX dispatch sites, selected functions, and selected vtables.
//
// Headless usage:
//   analyzeHeadless <project-dir> Gen3 -process sb4.exe -noanalysis \
//       -postScript Gen3NpcxDump.java <output> [func:<hex> ...] [vtable:<hex> ...]
//
// NPCX is stored as XCPN on disk, but engine comparisons use the scalar 0x4e504358.
// A vtable selector prints 40 slots and decompiles executable targets so the
// constructor -> vtable -> serialization virtual chain can be recovered repeatably.
//@category AWE

import ghidra.app.decompiler.DecompInterface;
import ghidra.app.decompiler.DecompileResults;
import ghidra.app.script.GhidraScript;
import ghidra.program.model.address.Address;
import ghidra.program.model.listing.Function;
import ghidra.program.model.listing.FunctionIterator;
import ghidra.program.model.listing.Instruction;
import ghidra.program.model.listing.InstructionIterator;
import ghidra.program.model.mem.Memory;
import ghidra.program.model.mem.MemoryBlock;
import ghidra.program.model.scalar.Scalar;

import java.io.BufferedWriter;
import java.io.FileWriter;
import java.io.PrintWriter;
import java.util.LinkedHashSet;
import java.util.Set;

public class Gen3NpcxDump extends GhidraScript {
    private static final long NPCX = 0x4e504358L;
    private static final int VTABLE_SLOTS = 40;

    private PrintWriter out;
    private DecompInterface decompiler;
    private final Set<Address> dumpedFunctions = new LinkedHashSet<>();

    @Override
    public void run() throws Exception {
        String[] args = getScriptArgs();
        if (args.length == 0) {
            throw new IllegalArgumentException(
                "usage: Gen3NpcxDump.java <output> [func:<hex> ...] [vtable:<hex> ...]");
        }

        out = new PrintWriter(new BufferedWriter(new FileWriter(args[0])));
        decompiler = new DecompInterface();
        decompiler.openProgram(currentProgram);

        try {
            out.println("=== PROGRAM " + currentProgram.getName() +
                " imagebase=" + currentProgram.getImageBase() + " ===");
            dumpNpcxImmediateFunctions();

            for (int i = 1; i < args.length; i++) {
                String selector = args[i];
                if (selector.startsWith("func:")) {
                    dumpFunctionAt(parseSelectorAddress(selector.substring("func:".length())),
                        "explicit selector " + selector);
                }
                else if (selector.startsWith("vtable:")) {
                    dumpVtable(parseSelectorAddress(selector.substring("vtable:".length())));
                }
                else {
                    throw new IllegalArgumentException("unknown selector: " + selector);
                }
            }
        }
        finally {
            decompiler.dispose();
            out.close();
        }
    }

    private Address parseSelectorAddress(String value) {
        String digits = value.startsWith("0x") || value.startsWith("0X") ? value.substring(2) : value;
        return toAddr(Long.parseUnsignedLong(digits, 16));
    }

    private void dumpNpcxImmediateFunctions() throws Exception {
        out.println();
        out.println("=== FUNCTIONS CONTAINING NPCX IMMEDIATE 0x4e504358 ===");

        Set<Address> hits = new LinkedHashSet<>();
        FunctionIterator functions = currentProgram.getFunctionManager().getFunctions(true);
        while (functions.hasNext() && !monitor.isCancelled()) {
            Function function = functions.next();
            InstructionIterator instructions = currentProgram.getListing()
                .getInstructions(function.getBody(), true);
            while (instructions.hasNext()) {
                Instruction instruction = instructions.next();
                if (containsScalar(instruction, NPCX)) {
                    hits.add(function.getEntryPoint());
                    out.println("hit=" + instruction.getAddress() + " function=" +
                        function.getName() + "@" + function.getEntryPoint() +
                        " instruction={" + instruction + "}");
                }
            }
        }

        for (Address entry : hits) {
            dumpFunctionAt(entry, "NPCX immediate");
        }
    }

    private static boolean containsScalar(Instruction instruction, long expected) {
        for (int operand = 0; operand < instruction.getNumOperands(); operand++) {
            for (Object object : instruction.getOpObjects(operand)) {
                if (object instanceof Scalar && ((Scalar)object).getUnsignedValue() == expected) {
                    return true;
                }
            }
        }
        return false;
    }

    private void dumpFunctionAt(Address address, String reason) throws Exception {
        Function function = getFunctionContaining(address);
        if (function == null && currentProgram.getListing().getInstructionAt(address) != null) {
            function = createFunction(address, null);
        }
        if (function == null) {
            out.println();
            out.println("=== FUNCTION " + address + " NOT FOUND (" + reason + ") ===");
            return;
        }
        if (!dumpedFunctions.add(function.getEntryPoint())) {
            out.println("already-dumped=" + function.getEntryPoint() + " reason=" + reason);
            return;
        }

        out.println();
        out.println("=== FUNCTION " + function.getName() + "@" + function.getEntryPoint() +
            " (" + reason + ") ===");
        out.println("body=" + function.getBody());
        out.println("--- instructions and direct flows ---");

        InstructionIterator instructions = currentProgram.getListing()
            .getInstructions(function.getBody(), true);
        while (instructions.hasNext()) {
            Instruction instruction = instructions.next();
            StringBuilder line = new StringBuilder();
            line.append(instruction.getAddress()).append("  ").append(instruction);
            Address[] flows = instruction.getFlows();
            if (flows.length > 0) {
                line.append("  flows=");
                for (int i = 0; i < flows.length; i++) {
                    if (i != 0) {
                        line.append(',');
                    }
                    Function target = getFunctionContaining(flows[i]);
                    line.append(flows[i]);
                    if (target != null) {
                        line.append('[').append(target.getName()).append('@')
                            .append(target.getEntryPoint()).append(']');
                    }
                }
            }
            out.println(line);
        }

        out.println("--- decompilation ---");
        DecompileResults result = decompiler.decompileFunction(function, 180, monitor);
        if (result != null && result.decompileCompleted()) {
            out.println(result.getDecompiledFunction().getC());
        }
        else {
            out.println("// decompile failed: " +
                (result == null ? "null result" : result.getErrorMessage()));
        }
    }

    private void dumpVtable(Address start) throws Exception {
        out.println();
        out.println("=== VTABLE " + start + " (" + VTABLE_SLOTS + " slots) ===");

        Memory memory = currentProgram.getMemory();
        Set<Address> executableTargets = new LinkedHashSet<>();
        for (int slot = 0; slot < VTABLE_SLOTS; slot++) {
            Address cell = start.add(4L * slot);
            long raw;
            try {
                raw = memory.getInt(cell) & 0xffffffffL;
            }
            catch (Exception exception) {
                out.println("slot=" + slot + " cell=" + cell + " unreadable=" + exception);
                continue;
            }

            Address target = toAddr(raw);
            MemoryBlock block = memory.getBlock(target);
            Function function = getFunctionContaining(target);
            boolean executable = block != null && block.isExecute();
            out.println("slot=" + slot + " byteOffset=0x" + Integer.toHexString(slot * 4) +
                " cell=" + cell + " target=" + target + " executable=" + executable +
                " function=" + (function == null ? "-" :
                    function.getName() + "@" + function.getEntryPoint()));
            if (executable) {
                executableTargets.add(target);
            }
        }

        for (Address target : executableTargets) {
            dumpFunctionAt(target, "vtable " + start);
        }
    }
}
