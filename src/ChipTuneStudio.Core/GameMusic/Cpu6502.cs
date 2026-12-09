namespace ChipTuneStudio.Core.GameMusic;

/// <summary>
/// NMOS 6502 core as found in the NES 2A03: no decimal arithmetic (the D flag is kept but ADC/SBC ignore it).
/// Implements all official opcodes plus the stable unofficial ones (NOPs, LAX, SAX, DCP, ISC, SLO, RLA, SRE, RRA,
/// ANC, ALR, ARR, AXS, LAS, $EB SBC). Jams and unstable opcodes behave as NOPs of the right size.
/// </summary>
public sealed class Cpu6502
{
    public byte A, X, Y, S = 0xFD, P = 0x24;
    public ushort PC;
    public Func<int, byte> Read = _ => 0;
    public Action<int, byte> Write = (_, _) => { };

    const byte FC = 0x01, FZ = 0x02, FI = 0x04, FD = 0x08, FB = 0x10, FU = 0x20, FV = 0x40, FN = 0x80;

    enum Mode : byte { Imp, Imm, Zp, ZpX, ZpY, Abs, AbsX, AbsY, Ind, IndX, IndY, Rel }

    static readonly Mode[] Modes = BuildModes();

    static readonly byte[] Cycles =
    [
        7,6,2,8,3,3,5,5,3,2,2,2,4,4,6,6, 2,5,2,8,4,4,6,6,2,4,2,7,4,4,7,7,
        6,6,2,8,3,3,5,5,4,2,2,2,4,4,6,6, 2,5,2,8,4,4,6,6,2,4,2,7,4,4,7,7,
        6,6,2,8,3,3,5,5,3,2,2,2,3,4,6,6, 2,5,2,8,4,4,6,6,2,4,2,7,4,4,7,7,
        6,6,2,8,3,3,5,5,4,2,2,2,5,4,6,6, 2,5,2,8,4,4,6,6,2,4,2,7,4,4,7,7,
        2,6,2,6,3,3,3,3,2,2,2,2,4,4,4,4, 2,6,2,6,4,4,4,4,2,5,2,5,5,5,5,5,
        2,6,2,6,3,3,3,3,2,2,2,2,4,4,4,4, 2,5,2,5,4,4,4,4,2,4,2,4,4,4,4,4,
        2,6,2,8,3,3,5,5,2,2,2,2,4,4,6,6, 2,5,2,8,4,4,6,6,2,4,2,7,4,4,7,7,
        2,6,2,8,3,3,5,5,2,2,2,2,4,4,6,6, 2,5,2,8,4,4,6,6,2,4,2,7,4,4,7,7,
    ];

    int addr;      // effective address of the current instruction (or of its immediate byte)
    bool crossed;  // indexed address crossed a page (read instructions take one more cycle)
    int cycles;

    static Mode[] BuildModes()
    {
        var m = new Mode[256];
        for (int op = 0; op < 256; op++)
        {
            int grp = op & 3, bbb = (op >> 2) & 7;
            bool yIndexed = op is 0x96 or 0x97 or 0xB6 or 0xB7 or 0x9E or 0x9F or 0xBE or 0xBF;
            m[op] = bbb switch
            {
                0 => grp switch
                {
                    0 => op == 0x20 ? Mode.Abs : op >= 0x80 ? Mode.Imm : Mode.Imp,
                    2 => op is 0x82 or 0xA2 or 0xC2 or 0xE2 ? Mode.Imm : Mode.Imp,
                    _ => Mode.IndX,
                },
                1 => Mode.Zp,
                2 => grp is 1 or 3 ? Mode.Imm : Mode.Imp,
                3 => op == 0x6C ? Mode.Ind : Mode.Abs,
                4 => grp switch { 0 => Mode.Rel, 2 => Mode.Imp, _ => Mode.IndY },
                5 => yIndexed ? Mode.ZpY : Mode.ZpX,
                6 => grp is 1 or 3 ? Mode.AbsY : Mode.Imp,
                _ => yIndexed ? Mode.AbsY : Mode.AbsX,
            };
        }
        return m;
    }

    byte Rd(int a) => Read(a & 0xFFFF);
    void Wr(int a, int v) => Write(a & 0xFFFF, (byte)v);
    byte Fetch() => Rd(PC++);
    int Fetch16() { int lo = Fetch(); return lo | Fetch() << 8; }
    void Push(int v) { Wr(0x100 | S, v); S--; }
    byte Pull() { S++; return Rd(0x100 | S); }

    /// <summary>Operand read for read-type instructions (adds the page-cross cycle).</summary>
    byte Ld() { if (crossed) cycles++; return Rd(addr); }

    bool Flag(byte f) => (P & f) != 0;
    void SetFlag(byte f, bool on) => P = (byte)(on ? P | f : P & ~f);
    byte ZN(int v) { v &= 0xFF; SetFlag(FZ, v == 0); SetFlag(FN, (v & 0x80) != 0); return (byte)v; }

    int Indexed(int baseAddr, int index)
    {
        int a = (baseAddr + index) & 0xFFFF;
        crossed = ((a ^ baseAddr) & 0xFF00) != 0;
        return a;
    }

    void Resolve(Mode mode)
    {
        crossed = false;
        switch (mode)
        {
            case Mode.Imm: addr = PC++; break;
            case Mode.Zp: addr = Fetch(); break;
            case Mode.ZpX: addr = (Fetch() + X) & 0xFF; break;
            case Mode.ZpY: addr = (Fetch() + Y) & 0xFF; break;
            case Mode.Abs: addr = Fetch16(); break;
            case Mode.AbsX: addr = Indexed(Fetch16(), X); break;
            case Mode.AbsY: addr = Indexed(Fetch16(), Y); break;
            case Mode.Ind: // JMP ($xxFF) reads the high byte from $xx00 (6502 page-wrap bug)
            {
                int p = Fetch16();
                addr = Rd(p) | Rd((p & 0xFF00) | ((p + 1) & 0xFF)) << 8;
                break;
            }
            case Mode.IndX:
            {
                int z = (Fetch() + X) & 0xFF;
                addr = Rd(z) | Rd((z + 1) & 0xFF) << 8;
                break;
            }
            case Mode.IndY:
            {
                int z = Fetch();
                addr = Indexed(Rd(z) | Rd((z + 1) & 0xFF) << 8, Y);
                break;
            }
            case Mode.Rel: addr = PC++; break;
        }
    }

    // ---- ALU helpers ----
    void Adc(int v)
    {
        int sum = A + v + (P & FC);
        SetFlag(FV, (~(A ^ v) & (A ^ sum) & 0x80) != 0);
        SetFlag(FC, sum > 0xFF);
        A = ZN(sum);
    }
    void Sbc(int v) => Adc(v ^ 0xFF);
    void Cmp(int reg, int v) { SetFlag(FC, reg >= v); ZN(reg - v); }
    byte Asl(int v) { SetFlag(FC, (v & 0x80) != 0); return ZN(v << 1); }
    byte Lsr(int v) { SetFlag(FC, (v & 1) != 0); return ZN(v >> 1); }
    byte Rol(int v) { int c = P & FC; SetFlag(FC, (v & 0x80) != 0); return ZN(v << 1 | c); }
    byte Ror(int v) { int c = (P & FC) << 7; SetFlag(FC, (v & 1) != 0); return ZN(v >> 1 | c); }

    /// <summary>Read-modify-write on memory. The real 6502's dummy write of the old value is skipped so register
    /// logs don't get duplicate writes.</summary>
    byte Rmw(Func<int, byte> f) { byte r = f(Rd(addr)); Wr(addr, r); return r; }

    void Branch(bool take)
    {
        sbyte off = (sbyte)Rd(addr);
        if (!take) return;
        int target = (PC + off) & 0xFFFF;
        cycles += ((target ^ PC) & 0xFF00) != 0 ? 2 : 1;
        PC = (ushort)target;
    }

    /// <summary>Executes one instruction and returns the number of CPU cycles it took.</summary>
    public int Step()
    {
        int op = Fetch();
        cycles = Cycles[op];
        Resolve(Modes[op]);
        switch (op & 3)
        {
            case 1: Group1(op); break;
            case 2: Group2(op); break;
            case 3: Group3(op); break;
            default: Group0(op); break;
        }
        return cycles;
    }

    // ORA AND EOR ADC STA LDA CMP SBC
    void Group1(int op)
    {
        switch (op >> 5)
        {
            case 0: A = ZN(A | Ld()); break;
            case 1: A = ZN(A & Ld()); break;
            case 2: A = ZN(A ^ Ld()); break;
            case 3: Adc(Ld()); break;
            case 4: if (op != 0x89) Wr(addr, A); break; // $89 = NOP #imm
            case 5: A = ZN(Ld()); break;
            case 6: Cmp(A, Ld()); break;
            default: Sbc(Ld()); break;
        }
    }

    // shifts, STX/LDX, DEC/INC, register transfers, and implied/immediate NOPs
    void Group2(int op)
    {
        int col = op & 0x1F;
        if (col == 0x02) { if (op == 0xA2) X = ZN(Ld()); return; } // LDX #imm; the rest are NOP #imm or jams
        if (col == 0x1A) { if (op == 0x9A) S = X; else if (op == 0xBA) X = ZN(S); return; } // TXS, TSX, NOPs
        if (col == 0x12) return; // jams: treat as 1-byte NOP
        if (col == 0x0A)
        {
            switch (op)
            {
                case 0x0A: A = Asl(A); break;
                case 0x2A: A = Rol(A); break;
                case 0x4A: A = Lsr(A); break;
                case 0x6A: A = Ror(A); break;
                case 0x8A: A = ZN(X); break;            // TXA
                case 0xAA: X = ZN(A); break;            // TAX
                case 0xCA: X = ZN(X - 1); break;        // DEX
            }                                           // $EA NOP
            return;
        }
        switch (op >> 5)
        {
            case 0: Rmw(Asl); break;
            case 1: Rmw(Rol); break;
            case 2: Rmw(Lsr); break;
            case 3: Rmw(Ror); break;
            case 4: if (op != 0x9E) Wr(addr, X); break; // STX ($9E SHX is unstable: NOP)
            case 5: X = ZN(Ld()); break;                 // LDX
            case 6: Rmw(v => ZN(v - 1)); break;          // DEC
            default: Rmw(v => ZN(v + 1)); break;         // INC
        }
    }

    // unofficial combined opcodes
    void Group3(int op)
    {
        if ((op & 0x1F) == 0x0B) // immediate column
        {
            int v = Ld();
            switch (op)
            {
                case 0x0B: case 0x2B: A = ZN(A & v); SetFlag(FC, (A & 0x80) != 0); break; // ANC
                case 0x4B: A = Lsr(A & v); break;                                          // ALR
                case 0x6B:                                                                 // ARR
                    A = ZN((A & v) >> 1 | (P & FC) << 7);
                    SetFlag(FC, (A & 0x40) != 0);
                    SetFlag(FV, (((A >> 6) ^ (A >> 5)) & 1) != 0);
                    break;
                case 0x8B: A = ZN(X & v); break;                                           // XAA (unstable; common approximation)
                case 0xAB: A = X = ZN(v); break;                                           // LXA (unstable; common approximation)
                case 0xCB: { int t = (A & X) - v; SetFlag(FC, t >= 0); X = ZN(t); break; } // AXS
                default: Sbc(v); break;                                                    // $EB SBC
            }
            return;
        }
        switch (op)
        {
            case 0x93: case 0x9B: case 0x9F: return;                            // SHA/TAS: unstable, NOP
            case 0xBB: { A = X = S = ZN(Ld() & S); return; }                    // LAS
        }
        switch (op >> 5)
        {
            case 0: A = ZN(A | Rmw(Asl)); break;                       // SLO
            case 1: A = ZN(A & Rmw(Rol)); break;                       // RLA
            case 2: A = ZN(A ^ Rmw(Lsr)); break;                       // SRE
            case 3: { byte r = Rmw(Ror); Adc(r); break; }              // RRA
            case 4: Wr(addr, A & X); break;                            // SAX
            case 5: A = X = ZN(Ld()); break;                           // LAX
            case 6: { byte r = Rmw(v => (byte)(v - 1)); Cmp(A, r); break; } // DCP
            default: { byte r = Rmw(v => (byte)(v + 1)); Sbc(r); break; }   // ISC
        }
    }

    // control flow, flags, stack, Y register, BIT, and the zp/abs NOPs
    void Group0(int op)
    {
        if ((op & 0x1F) == 0x10) // branches: BPL BMI BVC BVS BCC BCS BNE BEQ
        {
            byte f = (op >> 6) switch { 0 => FN, 1 => FV, 2 => FC, _ => FZ };
            Branch(Flag(f) == ((op & 0x20) != 0));
            return;
        }
        switch (op)
        {
            case 0x00: // BRK: skips a padding byte, pushes B set
                Push((PC + 1) >> 8); Push((PC + 1) & 0xFF); Push(P | FB | FU);
                P |= FI;
                PC = (ushort)(Rd(0xFFFE) | Rd(0xFFFF) << 8);
                break;
            case 0x20: Push((PC - 1) >> 8); Push((PC - 1) & 0xFF); PC = (ushort)addr; break; // JSR
            case 0x40: P = (byte)((Pull() & ~FB) | FU); PC = (ushort)(Pull() | Pull() << 8); break; // RTI
            case 0x60: PC = (ushort)((Pull() | Pull() << 8) + 1); break;                       // RTS
            case 0x4C: case 0x6C: PC = (ushort)addr; break;                                     // JMP
            case 0x08: Push(P | FB | FU); break;                                                // PHP
            case 0x28: P = (byte)((Pull() & ~FB) | FU); break;                                  // PLP
            case 0x48: Push(A); break;                                                          // PHA
            case 0x68: A = ZN(Pull()); break;                                                   // PLA
            case 0x18: P &= unchecked((byte)~FC); break;
            case 0x38: P |= FC; break;
            case 0x58: P &= unchecked((byte)~FI); break;
            case 0x78: P |= FI; break;
            case 0xB8: P &= unchecked((byte)~FV); break;
            case 0xD8: P &= unchecked((byte)~FD); break;
            case 0xF8: P |= FD; break;
            case 0x24: case 0x2C:                                                               // BIT
            {
                byte v = Rd(addr);
                SetFlag(FZ, (A & v) == 0); SetFlag(FV, (v & 0x40) != 0); SetFlag(FN, (v & 0x80) != 0);
                break;
            }
            case 0x84: case 0x8C: case 0x94: Wr(addr, Y); break;                              // STY
            case 0x88: Y = ZN(Y - 1); break;                                                    // DEY
            case 0x98: A = ZN(Y); break;                                                        // TYA
            case 0xA8: Y = ZN(A); break;                                                        // TAY
            case 0xA0: case 0xA4: case 0xAC: case 0xB4: case 0xBC: Y = ZN(Ld()); break;      // LDY
            case 0xC0: case 0xC4: case 0xCC: Cmp(Y, Ld()); break;                              // CPY
            case 0xE0: case 0xE4: case 0xEC: Cmp(X, Ld()); break;                              // CPX
            case 0xC8: Y = ZN(Y + 1); break;                                                    // INY
            case 0xE8: X = ZN(X + 1); break;                                                    // INX
            case 0x9C: break;                                                                   // SHY: unstable, NOP
            default: if (Modes[op] is Mode.AbsX) Ld(); break;                                   // NOPs (abs,X ones pay the page cross)
        }
    }
}
