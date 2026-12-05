; COVISR.ASM - procedura obslugi INT 8 dla COVOXTEST.EXE (Watcom wasm, model small, 8086).
; Powod: procedura w C (prolog Watcoma zapisuje wszystkie rejestry) kosztuje na 8088 ok. 1000 taktow na probke - przy 11 kHz
; procesor nie nadazal. Tutaj: odczyt tablicy, krok fazy, OUT 378h, licznik zapisow, EOI albo lancuch do BIOS-u (18,2 Hz).
; Dane wspolne z covoxtest.c (DGROUP; Watcom C dodaje prefiks _ do zmiennych): _covox_cur (offset tablicy przebiegu), _covox_phase, _covox_step, _covox_divisor,
; _covox_acc (16-bit, przepelnienie co 65536 taktow PIT), _covox_writes (32-bit), _covox_last, _covox_old_int8 (stary wektor 8).
        .8086
        .model small
        .data
        extrn _covox_cur:word
        extrn _covox_phase:word
        extrn _covox_step:word
        extrn _covox_divisor:word
        extrn _covox_acc:word
        extrn _covox_writes:dword
        extrn _covox_last:byte
        extrn _covox_old_int8:dword
        .code
        public covox_isr_
covox_isr_ proc far
        push ax
        push bx
        push dx
        push ds
        mov ax, @data
        mov ds, ax
        mov bx, _covox_phase          ; stara faza; bh = indeks tablicy (faza >> 8)
        mov ax, bx
        add ax, _covox_step
        mov _covox_phase, ax          ; nowa faza
        mov bl, bh
        mov bh, 0
        add bx, _covox_cur            ; &tablica[indeks]
        mov al, [bx]
        mov _covox_last, al
        mov dx, 378h                 ; tylko dane LPT1: 379h/37Ah nie sa dotykane
        out dx, al
        add word ptr _covox_writes, 1
        adc word ptr _covox_writes+2, 0
        mov ax, _covox_acc
        add ax, _covox_divisor
        mov _covox_acc, ax
        cmp ax, _covox_divisor
        jb chain                     ; przepelnienie 16-bit: BIOS dostaje swoj tik (18,2 Hz) i sam robi EOI
        mov al, 20h
        out 20h, al
        jmp short done
chain:  pushf                        ; ramka przerwania dla starej procedury (ona konczy sie IRET-em)
        call dword ptr _covox_old_int8
done:   pop ds
        pop dx
        pop bx
        pop ax
        iret
covox_isr_ endp
        end
