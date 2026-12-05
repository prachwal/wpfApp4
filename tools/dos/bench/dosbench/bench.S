# BENCH.COM - mikrobenchmark CPU (8088) i koprocesora (8087) dla emulowanego IBM PC.
#
# Mierzy koszt pojedynczej instrukcji w taktach zegara CPU (4,77 MHz) z dokladnoscia 0,1 taktu i drukuje go razem z liczba
# blokow i tikow BIOS, z ktorych wynik policzono. Czas: licznik tikow BIOS (0040:006C, 18,2 Hz; jeden tik = 262144 taktow CPU).
# Kazdy test synchronizuje sie na krawedz tiku i dziala >= 36 tikow (~2 s). Wynik na instrukcje = czas jednej iteracji petli /
# liczba powtorzen ciala, pomniejszony o narzut petli (test "petla pusta").
#
# Tylko instrukcje 8086/8088 i 8087 (bez 186+), wiec program dziala tez na prawdziwym sprzecie.
# Skladnia GNU as (Intel, 16-bitowy .COM).   Budowa w WSL:  tools/dosbench/build.sh
        .intel_syntax noprefix
        .code16
        .arch i8086
        .arch .8087                     # asembler odrzuci kazda instrukcje spoza 8086/8087

# ----------------------------------------------------------------------------------------------------------------------
# test_cpu name, log2(iteracji petli w bloku), powtorzenia ciala w iteracji (16 albo 1), "cialo"
# Pomiar: bloki petli az uplynie 36 tikow; wynik (dziesiate czesci taktu na instrukcje, bez narzutu petli) zwraca AX.
.macro test_cpu name, inner_log, rep, body
        mov     dx, offset \name
        call    print
        mov     bx, offset buf
        mov     cx, 3
        mov     ax, 0x0000
        mov     word ptr [bx], 0x4321
        call    wait_tick               # synchronizacja na krawedz tiku
        mov     word ptr [t0], ax
        mov     word ptr [blocks], 0
1:      mov     bp, 1 << \inner_log
2:
        .rept \rep
        \body
        .endr
        dec     bp
        jnz     2b
        inc     word ptr [blocks]
        call    get_tick
        sub     ax, word ptr [t0]
        cmp     ax, 36
        jb      1b
        mov     word ptr [ticks], ax
        mov     cl, \inner_log
        .if \rep == 16
        add     cl, 4
        mov     word ptr [ovmul], 1
        .else
        mov     word ptr [ovmul], 16     # jedno powtorzenie w iteracji: odejmij narzut calej petli (16 x narzut na instrukcje)
        .endif
        call    report
.endm

# test_fpu: jak test_cpu, ale 8 powtorzen ciala w iteracji; bx wskazuje dane zmiennoprzecinkowe.
.macro test_fpu name, inner_log, body
        mov     dx, offset \name
        call    print
        mov     bx, offset dbl
        call    wait_tick
        mov     word ptr [t0], ax
        mov     word ptr [blocks], 0
1:      mov     bp, 1 << \inner_log
2:
        .rept 8
        \body
        .endr
        dec     bp
        jnz     2b
        inc     word ptr [blocks]
        call    get_tick
        sub     ax, word ptr [t0]
        cmp     ax, 36
        jb      1b
        mov     word ptr [ticks], ax
        mov     cl, \inner_log
        add     cl, 3
        mov     word ptr [ovmul], 1
        call    report
.endm

        .text
        .globl _start
_start:
        mov     dx, offset banner
        call    print
        # --- wykrywanie 8087 (FNINIT + FNSTSW; bez koprocesora slowo statusu zostaje 5A5Ah)
        mov     word ptr [fsw], 0x5A5A
        fninit
        fnstsw  word ptr [fsw]
        cmp     byte ptr [fsw], 0
        jne     1f
        mov     byte ptr [have_fpu], 1
        mov     dx, offset fpu_yes
        call    print
        jmp     2f
1:      mov     dx, offset fpu_no
        call    print
2:      mov     dx, offset header
        call    print

        # --- wlasna procedura przerwania INT 60h = sam IRET (mierzymy koszt wejscia i wyjscia z przerwania) ---
        xor     ax, ax
        mov     es, ax
        mov     word ptr es:[0x180], offset isr_stub
        mov     word ptr es:[0x182], cs
        push    cs
        pop     es

        # --- testy CPU ---
        test_cpu t_overhead, 12, 16, ""
        mov     word ptr [overhead], ax         # narzut petli na jedna instrukcje (x10)
        test_cpu t_nop,      12, 16, "nop"
        test_cpu t_movrr,    12, 16, "mov ax, bx"
        test_cpu t_addrr,    12, 16, "add ax, bx"
        test_cpu t_inc,      12, 16, "inc ax"
        test_cpu t_xchg,     12, 16, "xchg ax, bx"
        test_cpu t_movrm,    12, 16, "mov ax, [bx]"
        test_cpu t_movmr,    12, 16, "mov [bx], ax"
        test_cpu t_movrm8,   12, 16, "mov al, [bx]"
        test_cpu t_pushpop,  12, 16, "push ax; pop ax"
        test_cpu t_shl,      12, 16, "shl ax, 1"
        test_cpu t_cmpjmp,   12, 16, "cmp ax, bx; jne 9f; 9:"
        test_cpu t_mul16,     8, 16, "mul cx"
        test_cpu t_imul16,    8, 16, "imul cx"
        test_cpu t_div16,     8, 16, "mov ax, 0x7FFF; xor dx, dx; div bx"
        test_cpu t_movsw,     3,  1, "mov si, offset buf; mov di, offset buf2; mov cx, 256; cld; rep movsw"
        test_cpu t_stosb,     3,  1, "mov di, offset buf2; mov cx, 256; cld; rep stosb"
        test_cpu t_int60,     8,  1, "int 0x60"

        # --- testy FPU ---
        cmp     byte ptr [have_fpu], 0
        jne     1f
        jmp     fpu_done
1:      fninit
        fld1
        fld1
        fadd    st(0), st(1)                    # st(0) = 2,0   st(1) = 1,0
        fwait
        mov     word ptr [overhead], 0
        test_fpu f_overhead, 8, "fwait"
        mov     word ptr [overhead], ax         # baza FPU: petla + 1 x FWAIT
        test_fpu f_faddsub,  8, "fwait; fadd st(0), st(1); fwait; fsub st(0), st(1)"
        test_fpu f_fmuldiv,  7, "fwait; fmul st(0), st(1); fwait; fdiv st(0), st(1)"
        test_fpu f_fsqrt,    7, "fwait; fsqrt; fwait; fmul st(0), st(0)"
        test_fpu f_fxch,     8, "fwait; fxch st(1)"
        test_fpu f_fldstp,   8, "fwait; fld qword ptr [bx]; fwait; fstp qword ptr [bx+8]"
        test_fpu f_fildist,  8, "fwait; fild word ptr [bx+16]; fwait; fistp word ptr [bx+18]"
fpu_done:
        mov     dx, offset done
        call    print
        mov     ax, 0x4C00
        int     0x21

isr_stub:
        iret

# get_tick: AX = mlodsze slowo licznika tikow BIOS.  wait_tick: czeka na zmiane tiku, zwraca nowy tik w AX.
get_tick:
        push    es
        mov     ax, 0x40
        mov     es, ax
        mov     ax, es:[0x6C]
        pop     es
        ret

wait_tick:
        call    get_tick
        mov     dx, ax
1:      call    get_tick
        cmp     ax, dx
        je      1b
        ret

# report: wynik = ticks * 262144 * 10 / (blocks << CL) = (ticks * 40 << 16 >> CL) / blocks, odjety narzut petli.
# Wejscie: CL = log2(iteracje w bloku * powtorzenia ciala).  Wyjscie: AX = takty x10 na instrukcje (netto), wydrukowane.
report:
        mov     ax, word ptr [ticks]
        mov     dx, 40
        mul     dx                      # AX = ticks * 40
        mov     dx, ax                  # licznik 32-bit: DX:AX = (ticks*40) << 16
        xor     ax, ax
        xor     ch, ch
        jcxz    2f
1:      shr     dx, 1                   # >> CL
        rcr     ax, 1
        loop    1b
2:      mov     bx, word ptr [blocks]
        mov     cx, ax                  # zachowaj mlodsze slowo licznika
        mov     ax, dx
        xor     dx, dx
        div     bx                      # starsze slowo ilorazu (ignorowane), DX = reszta
        mov     ax, cx
        div     bx                      # AX = iloraz (takty x10, z narzutem)
        mov     word ptr [raw], ax
        mov     cx, ax
        mov     ax, word ptr [overhead]
        mul     word ptr [ovmul]
        xchg    ax, cx                  # AX = wynik z narzutem, CX = narzut do odjecia
        sub     ax, cx
        jnc     3f
        xor     ax, ax
3:      push    ax
        call    print_tenths
        mov     dx, offset clk_txt
        call    print
        mov     ax, word ptr [blocks]
        call    print_u16
        mov     dx, offset ticks_txt
        call    print
        mov     ax, word ptr [ticks]
        call    print_u16
        mov     dx, offset nl
        call    print
        pop     ax
        ret

# print_tenths: AX (x10) -> "NNN.N"
print_tenths:
        xor     dx, dx
        mov     bx, 10
        div     bx
        push    dx
        call    print_u16
        mov     dl, '.'
        mov     ah, 2
        int     0x21
        pop     dx
        add     dl, '0'
        mov     ah, 2
        int     0x21
        ret

print_u16:
        push    ax
        push    bx
        push    cx
        push    dx
        xor     cx, cx
        mov     bx, 10
1:      xor     dx, dx
        div     bx
        push    dx
        inc     cx
        test    ax, ax
        jnz     1b
2:      pop     dx
        add     dl, '0'
        mov     ah, 2
        int     0x21
        loop    2b
        pop     dx
        pop     cx
        pop     bx
        pop     ax
        ret

print:
        mov     ah, 9
        int     0x21
        ret

banner:     .ascii "BENCH.COM - mikrobenchmark CPU i FPU (takty CPU na instrukcje)\r\n$"
fpu_yes:    .ascii "8087: jest\r\n$"
fpu_no:     .ascii "8087: brak (testy FPU pominiete)\r\n$"
header:     .ascii "test             takty/instr   bloki  tiki\r\n$"
done:       .ascii "Koniec.\r\n$"
clk_txt:    .ascii " clk  b=$"
ticks_txt:  .ascii " t=$"
nl:         .ascii "\r\n$"

t_overhead: .ascii "petla pusta    $"
t_nop:      .ascii "nop            $"
t_movrr:    .ascii "mov ax,bx      $"
t_addrr:    .ascii "add ax,bx      $"
t_inc:      .ascii "inc ax         $"
t_xchg:     .ascii "xchg ax,bx     $"
t_movrm:    .ascii "mov ax,[bx]    $"
t_movmr:    .ascii "mov [bx],ax    $"
t_movrm8:   .ascii "mov al,[bx]    $"
t_pushpop:  .ascii "push+pop ax    $"
t_shl:      .ascii "shl ax,1       $"
t_cmpjmp:   .ascii "cmp+jne(taken) $"
t_mul16:    .ascii "mul cx         $"
t_imul16:   .ascii "imul cx        $"
t_div16:    .ascii "mov+xor+div bx $"
t_movsw:    .ascii "rep movsw 256w $"
t_stosb:    .ascii "rep stosb 256b $"
t_int60:    .ascii "int 60h+iret   $"
f_overhead: .ascii "fwait          $"
f_faddsub:  .ascii "fadd+fsub      $"
f_fmuldiv:  .ascii "fmul+fdiv      $"
f_fsqrt:    .ascii "fsqrt+fmul     $"
f_fxch:     .ascii "fxch           $"
f_fldstp:   .ascii "fld+fstp m64   $"
f_fildist:  .ascii "fild+fistp m16 $"

have_fpu:   .byte 0
            .align 2
fsw:        .word 0
t0:         .word 0
ticks:      .word 0
blocks:     .word 0
raw:        .word 0
ovmul:      .word 1
overhead:   .word 0
dbl:        .double 1.5
            .double 0.0
            .word 7
            .word 0
buf:        .fill 512, 1, 0x55
buf2:       .fill 512, 1, 0
