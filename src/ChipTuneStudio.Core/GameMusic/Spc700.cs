namespace ChipTuneStudio.Core.GameMusic;

/// <summary>
/// The Sony SPC700, the 8-bit CPU of the SNES sound unit. Memory goes through <see cref="Read"/> and <see cref="Write"/>;
/// <see cref="Step"/> runs one instruction and returns how many CPU cycles it took.
/// </summary>
public sealed class Spc700
{
    // Cycles per opcode (branches add 2 when taken).
    static readonly byte[] Cycles =
    {
        2,8,4,5,3,4,3,6,2,6,5,4,5,4,6,8,  // 0x
        2,8,4,5,4,5,5,6,5,5,6,5,2,2,4,6,  // 1x
        2,8,4,5,3,4,3,6,2,6,5,4,5,4,5,4,  // 2x
        2,8,4,5,4,5,5,6,5,5,6,5,2,2,3,8,  // 3x
        2,8,4,5,3,4,3,6,2,6,4,4,5,4,6,6,  // 4x
        2,8,4,5,4,5,5,6,5,5,4,5,2,2,4,3,  // 5x
        2,8,4,5,3,4,3,6,2,6,4,4,5,4,5,5,  // 6x
        2,8,4,5,4,5,5,6,5,5,5,5,2,2,3,6,  // 7x
        2,8,4,5,3,4,3,6,2,6,5,4,5,2,4,5,  // 8x
        2,8,4,5,4,5,5,6,5,5,5,5,2,2,12,5, // 9x
        3,8,4,5,3,4,3,6,2,6,4,4,5,2,4,4,  // Ax
        2,8,4,5,4,5,5,6,5,5,5,5,2,2,3,4,  // Bx
        3,8,4,5,4,5,4,7,2,5,6,4,5,2,4,9,  // Cx
        2,8,4,5,5,6,6,7,4,5,5,5,2,2,6,3,  // Dx
        2,8,4,5,3,4,3,6,2,4,5,3,4,3,4,3,  // Ex
        2,8,4,5,4,5,5,6,3,4,5,4,2,2,4,3,  // Fx
    };

    public byte A, X, Y, SP;
    public ushort PC;
    public bool N, V, P, B, H, I, Z, C;

    /// <summary>True after SLEEP or STOP: the CPU is halted and <see cref="Step"/> only burns cycles.</summary>
    public bool Halted { get; set; }

    public Func<int, byte> Read { get; set; }
    public Action<int, byte> Write { get; set; }

    public Spc700(Func<int, byte> read, Action<int, byte> write) { Read = read; Write = write; }

    public byte PSW
    {
        get => (byte)((N ? 0x80 : 0) | (V ? 0x40 : 0) | (P ? 0x20 : 0) | (B ? 0x10 : 0) |
                      (H ? 0x08 : 0) | (I ? 0x04 : 0) | (Z ? 0x02 : 0) | (C ? 0x01 : 0));
        set
        {
            N = (value & 0x80) != 0; V = (value & 0x40) != 0; P = (value & 0x20) != 0; B = (value & 0x10) != 0;
            H = (value & 0x08) != 0; I = (value & 0x04) != 0; Z = (value & 0x02) != 0; C = (value & 0x01) != 0;
        }
    }

    public int YA => Y << 8 | A;

    // ---- helpers ----
    int Rd(int a) => Read(a & 0xFFFF);
    void Wr(int a, int v) => Write(a & 0xFFFF, (byte)v);
    int Fetch() => Read(PC++);
    int Fetch16() { int lo = Fetch(); return lo | Fetch() << 8; }
    int Dp(int d) => (P ? 0x100 : 0) | (d & 0xFF);
    int DpWord(int d) => Rd(Dp(d)) | Rd(Dp(d + 1)) << 8;
    int IndX() => DpWord(Fetch() + X);                     // [d+X]
    int IndY() => (DpWord(Fetch()) + Y) & 0xFFFF;          // [d]+Y
    void NZ(int v) { N = (v & 0x80) != 0; Z = (v & 0xFF) == 0; }
    void Push(int v) { Wr(0x100 | SP, v); SP--; }
    int Pop() { SP++; return Rd(0x100 | SP); }
    void PushPC() { Push(PC >> 8); Push(PC & 0xFF); }
    int Branch(bool take, int rel) { if (!take) return 0; PC = (ushort)(PC + (sbyte)rel); return 2; }
    (int Addr, int Bit) MemBit() { int w = Fetch16(); return (w & 0x1FFF, w >> 13); }

    int Adc(int a, int b)
    {
        int r = a + b + (C ? 1 : 0);
        V = (~(a ^ b) & (a ^ r) & 0x80) != 0;
        H = ((a ^ b ^ r) & 0x10) != 0;
        C = r > 0xFF;
        NZ(r);
        return r & 0xFF;
    }

    void Cmp(int a, int b) { int r = a - b; C = r >= 0; NZ(r); }

    // OR, AND, EOR, CMP, ADC, SBC (CMP returns a unchanged).
    int Alu(int kind, int a, int b)
    {
        switch (kind)
        {
            case 0: a |= b; NZ(a); return a;
            case 1: a &= b; NZ(a); return a;
            case 2: a ^= b; NZ(a); return a;
            case 3: Cmp(a, b); return a;
            case 4: return Adc(a, b);
            default: return Adc(a, b ^ 0xFF);
        }
    }

    // ASL, ROL, LSR, ROR, DEC, INC.
    int Shift(int kind, int v)
    {
        int r;
        switch (kind)
        {
            case 0: r = v << 1; C = (v & 0x80) != 0; break;
            case 1: r = v << 1 | (C ? 1 : 0); C = (v & 0x80) != 0; break;
            case 2: r = v >> 1; C = (v & 1) != 0; break;
            case 3: r = v >> 1 | (C ? 0x80 : 0); C = (v & 1) != 0; break;
            case 4: r = v - 1; break;
            default: r = v + 1; break;
        }
        NZ(r);
        return r & 0xFF;
    }

    /// <summary>Runs one instruction and returns its cycle count.</summary>
    public int Step()
    {
        if (Halted) return 2;
        int op = Fetch();
        int cycles = Cycles[op];
        int lo = op & 0x0F;

        // The regular ALU block: OR/AND/EOR/CMP/ADC/SBC in columns 4-9 of rows 0-B.
        if (op < 0xC0 && lo >= 4 && lo <= 9)
        {
            int kind = op >> 5;
            bool odd = (op & 0x10) != 0;
            int addr;
            switch (lo)
            {
                case 4: addr = odd ? Dp(Fetch() + X) : Dp(Fetch()); break;
                case 5: addr = odd ? (Fetch16() + X) & 0xFFFF : Fetch16(); break;
                case 6: addr = odd ? (Fetch16() + Y) & 0xFFFF : Dp(X); break;
                case 7: addr = odd ? IndY() : IndX(); break;
                case 8:
                    if (!odd) { A = (byte)Alu(kind, A, Fetch()); return cycles; }
                    {
                        int imm = Fetch(), d = Dp(Fetch());
                        int r = Alu(kind, Rd(d), imm);
                        if (kind != 3) Wr(d, r);
                    }
                    return cycles;
                default:
                    {
                        int src, dst;
                        if (!odd) { src = Rd(Dp(Fetch())); dst = Dp(Fetch()); }
                        else { src = Rd(Dp(Y)); dst = Dp(X); }
                        int r = Alu(kind, Rd(dst), src);
                        if (kind != 3) Wr(dst, r);
                    }
                    return cycles;
            }
            A = (byte)Alu(kind, A, Rd(addr));
            return cycles;
        }

        // Shift / rotate / INC / DEC in columns B and C of rows 0-B.
        if (op < 0xC0 && (lo == 0x0B || lo == 0x0C))
        {
            int kind = op >> 5;
            bool odd = (op & 0x10) != 0;
            if (lo == 0x0C && odd) { A = (byte)Shift(kind, A); return cycles; }
            int addr = lo == 0x0B ? (odd ? Dp(Fetch() + X) : Dp(Fetch())) : Fetch16();
            Wr(addr, Shift(kind, Rd(addr)));
            return cycles;
        }

        switch (lo)
        {
            case 0x01: // TCALL n
                {
                    int v = 0xFFDE - 2 * (op >> 4);
                    PushPC();
                    PC = (ushort)(Rd(v) | Rd(v + 1) << 8);
                    return cycles;
                }
            case 0x02: // SET1 / CLR1 d.n
                {
                    int d = Dp(Fetch()), bit = 1 << (op >> 5);
                    int v = Rd(d);
                    Wr(d, (op & 0x10) == 0 ? v | bit : v & ~bit);
                    return cycles;
                }
            case 0x03: // BBS / BBC d.n, r
                {
                    int v = Rd(Dp(Fetch())), rel = Fetch();
                    bool set = (v >> (op >> 5) & 1) != 0;
                    return cycles + Branch(set == ((op & 0x10) == 0), rel);
                }
        }

        switch (op)
        {
            // ---- column 0: flags and branches ----
            case 0x00: break;
            case 0x10: return cycles + Branch(!N, Fetch());
            case 0x20: P = false; break;
            case 0x30: return cycles + Branch(N, Fetch());
            case 0x40: P = true; break;
            case 0x50: return cycles + Branch(!V, Fetch());
            case 0x60: C = false; break;
            case 0x70: return cycles + Branch(V, Fetch());
            case 0x80: C = true; break;
            case 0x90: return cycles + Branch(!C, Fetch());
            case 0xA0: I = true; break;
            case 0xB0: return cycles + Branch(C, Fetch());
            case 0xC0: I = false; break;
            case 0xD0: return cycles + Branch(!Z, Fetch());
            case 0xE0: V = false; H = false; break;
            case 0xF0: return cycles + Branch(Z, Fetch());

            // ---- stores and loads in rows C-F ----
            case 0xC4: Wr(Dp(Fetch()), A); break;
            case 0xD4: Wr(Dp(Fetch() + X), A); break;
            case 0xC5: Wr(Fetch16(), A); break;
            case 0xD5: Wr(Fetch16() + X, A); break;
            case 0xC6: Wr(Dp(X), A); break;
            case 0xD6: Wr(Fetch16() + Y, A); break;
            case 0xC7: Wr(IndX(), A); break;
            case 0xD7: Wr(IndY(), A); break;
            case 0xC8: Cmp(X, Fetch()); break;
            case 0xD8: Wr(Dp(Fetch()), X); break;
            case 0xC9: Wr(Fetch16(), X); break;
            case 0xD9: Wr(Dp(Fetch() + Y), X); break;
            case 0xCB: Wr(Dp(Fetch()), Y); break;
            case 0xDB: Wr(Dp(Fetch() + X), Y); break;
            case 0xCC: Wr(Fetch16(), Y); break;

            case 0xE4: A = (byte)Rd(Dp(Fetch())); NZ(A); break;
            case 0xF4: A = (byte)Rd(Dp(Fetch() + X)); NZ(A); break;
            case 0xE5: A = (byte)Rd(Fetch16()); NZ(A); break;
            case 0xF5: A = (byte)Rd(Fetch16() + X); NZ(A); break;
            case 0xE6: A = (byte)Rd(Dp(X)); NZ(A); break;
            case 0xF6: A = (byte)Rd(Fetch16() + Y); NZ(A); break;
            case 0xE7: A = (byte)Rd(IndX()); NZ(A); break;
            case 0xF7: A = (byte)Rd(IndY()); NZ(A); break;
            case 0xE8: A = (byte)Fetch(); NZ(A); break;
            case 0xF8: X = (byte)Rd(Dp(Fetch())); NZ(X); break;
            case 0xE9: X = (byte)Rd(Fetch16()); NZ(X); break;
            case 0xF9: X = (byte)Rd(Dp(Fetch() + Y)); NZ(X); break;
            case 0xEB: Y = (byte)Rd(Dp(Fetch())); NZ(Y); break;
            case 0xFB: Y = (byte)Rd(Dp(Fetch() + X)); NZ(Y); break;
            case 0xEC: Y = (byte)Rd(Fetch16()); NZ(Y); break;
            case 0xFA: { int s = Rd(Dp(Fetch())); Wr(Dp(Fetch()), s); break; }
            case 0x8F: { int imm = Fetch(); Wr(Dp(Fetch()), imm); break; }
            case 0xAF: Wr(Dp(X), A); X++; break;
            case 0xBF: A = (byte)Rd(Dp(X)); X++; NZ(A); break;

            // ---- register moves, INC/DEC of X/Y, immediates ----
            case 0x1D: X--; NZ(X); break;
            case 0x3D: X++; NZ(X); break;
            case 0xDC: Y--; NZ(Y); break;
            case 0xFC: Y++; NZ(Y); break;
            case 0x5D: X = A; NZ(X); break;
            case 0x7D: A = X; NZ(A); break;
            case 0xDD: A = Y; NZ(A); break;
            case 0xFD: Y = A; NZ(Y); break;
            case 0x9D: X = SP; NZ(X); break;
            case 0xBD: SP = X; break;
            case 0x8D: Y = (byte)Fetch(); NZ(Y); break;
            case 0xCD: X = (byte)Fetch(); NZ(X); break;
            case 0xAD: Cmp(Y, Fetch()); break;
            case 0x1E: Cmp(X, Rd(Fetch16())); break;
            case 0x3E: Cmp(X, Rd(Dp(Fetch()))); break;
            case 0x5E: Cmp(Y, Rd(Fetch16())); break;
            case 0x7E: Cmp(Y, Rd(Dp(Fetch()))); break;
            case 0xED: C = !C; break;

            // ---- stack ----
            case 0x0D: Push(PSW); break;
            case 0x2D: Push(A); break;
            case 0x4D: Push(X); break;
            case 0x6D: Push(Y); break;
            case 0x8E: PSW = (byte)Pop(); break;
            case 0xAE: A = (byte)Pop(); break;
            case 0xCE: X = (byte)Pop(); break;
            case 0xEE: Y = (byte)Pop(); break;

            // ---- bit operations on memory ----
            case 0x0A: { var (a, b) = MemBit(); C |= (Rd(a) >> b & 1) != 0; break; }
            case 0x2A: { var (a, b) = MemBit(); C |= (Rd(a) >> b & 1) == 0; break; }
            case 0x4A: { var (a, b) = MemBit(); C &= (Rd(a) >> b & 1) != 0; break; }
            case 0x6A: { var (a, b) = MemBit(); C &= (Rd(a) >> b & 1) == 0; break; }
            case 0x8A: { var (a, b) = MemBit(); C ^= (Rd(a) >> b & 1) != 0; break; }
            case 0xAA: { var (a, b) = MemBit(); C = (Rd(a) >> b & 1) != 0; break; }
            case 0xCA: { var (a, b) = MemBit(); int v = Rd(a); Wr(a, C ? v | 1 << b : v & ~(1 << b)); break; }
            case 0xEA: { var (a, b) = MemBit(); Wr(a, Rd(a) ^ 1 << b); break; }
            case 0x0E: { int a = Fetch16(), v = Rd(a); NZ(A - v); Wr(a, v | A); break; }
            case 0x4E: { int a = Fetch16(), v = Rd(a); NZ(A - v); Wr(a, v & ~A); break; }

            // ---- 16-bit ----
            case 0x1A:
            case 0x3A:
                {
                    int d = Fetch();
                    int v = (DpWord(d) + (op == 0x3A ? 1 : -1)) & 0xFFFF;
                    Wr(Dp(d), v); Wr(Dp(d + 1), v >> 8);
                    N = (v & 0x8000) != 0; Z = v == 0;
                    break;
                }
            case 0x5A:
                {
                    int r = YA - DpWord(Fetch());
                    C = r >= 0; N = (r & 0x8000) != 0; Z = (r & 0xFFFF) == 0;
                    break;
                }
            case 0x7A:
            case 0x9A:
                {
                    int ya = YA, w = DpWord(Fetch());
                    int r;
                    if (op == 0x7A)
                    {
                        r = ya + w;
                        C = r > 0xFFFF;
                        V = (~(ya ^ w) & (ya ^ r) & 0x8000) != 0;
                        H = ((ya ^ w ^ r) & 0x1000) != 0;
                    }
                    else
                    {
                        r = ya - w;
                        C = r >= 0;
                        V = ((ya ^ w) & (ya ^ r) & 0x8000) != 0;
                        H = ((ya ^ w ^ r) & 0x1000) == 0;
                    }
                    r &= 0xFFFF;
                    A = (byte)r; Y = (byte)(r >> 8);
                    N = (r & 0x8000) != 0; Z = r == 0;
                    break;
                }
            case 0xBA:
                {
                    int d = Fetch();
                    A = (byte)Rd(Dp(d)); Y = (byte)Rd(Dp(d + 1));
                    N = (Y & 0x80) != 0; Z = (A | Y) == 0;
                    break;
                }
            case 0xDA: { int d = Fetch(); Wr(Dp(d), A); Wr(Dp(d + 1), Y); break; }

            // ---- compare-and-branch, loops ----
            case 0x2E: { int v = Rd(Dp(Fetch())), rel = Fetch(); return cycles + Branch(A != v, rel); }
            case 0xDE: { int v = Rd(Dp(Fetch() + X)), rel = Fetch(); return cycles + Branch(A != v, rel); }
            case 0x6E:
                {
                    int d = Dp(Fetch()), rel = Fetch();
                    int v = (Rd(d) - 1) & 0xFF;
                    Wr(d, v);
                    return cycles + Branch(v != 0, rel);
                }
            case 0xFE: { int rel = Fetch(); Y--; return cycles + Branch(Y != 0, rel); }

            // ---- jumps, calls, returns ----
            case 0x2F: PC = (ushort)(PC + 1 + (sbyte)Rd(PC)); break;
            case 0x5F: PC = (ushort)Fetch16(); break;
            case 0x1F: { int a = (Fetch16() + X) & 0xFFFF; PC = (ushort)(Rd(a) | Rd(a + 1) << 8); break; }
            case 0x3F: { int a = Fetch16(); PushPC(); PC = (ushort)a; break; }
            case 0x4F: { int u = Fetch(); PushPC(); PC = (ushort)(0xFF00 | u); break; }
            case 0x6F: { int l = Pop(); PC = (ushort)(l | Pop() << 8); break; }
            case 0x7F: { PSW = (byte)Pop(); int l = Pop(); PC = (ushort)(l | Pop() << 8); break; }
            case 0x0F:
                PushPC(); Push(PSW);
                B = true; I = false;
                PC = (ushort)(Rd(0xFFDE) | Rd(0xFFDF) << 8);
                break;

            // ---- arithmetic specials ----
            case 0x9F: A = (byte)(A >> 4 | A << 4); NZ(A); break;
            case 0xCF:
                {
                    int r = Y * A;
                    A = (byte)r; Y = (byte)(r >> 8);
                    NZ(Y);
                    break;
                }
            case 0x9E:
                {
                    // Hardware division: results for quotients over 511 follow the chip's shift/subtract quirk.
                    int ya = YA;
                    V = Y >= X;
                    H = (Y & 15) >= (X & 15);
                    if (Y < X << 1)
                    {
                        A = (byte)(ya / X); Y = (byte)(ya % X);
                    }
                    else
                    {
                        A = (byte)(255 - (ya - (X << 9)) / (256 - X));
                        Y = (byte)(X + (ya - (X << 9)) % (256 - X));
                    }
                    NZ(A);
                    break;
                }
            case 0xDF:
                if (C || A > 0x99) { A += 0x60; C = true; }
                if (H || (A & 15) > 9) A += 0x06;
                NZ(A);
                break;
            case 0xBE:
                if (!C || A > 0x99) { A -= 0x60; C = false; }
                if (!H || (A & 15) > 9) A -= 0x06;
                NZ(A);
                break;

            // ---- halt ----
            case 0xEF:
            case 0xFF:
                Halted = true;
                break;

            default:
                throw new InvalidOperationException($"SPC700 opcode {op:X2} not handled"); // unreachable
        }
        return cycles;
    }
}
