; 80386 protected-mode acceptance program. Success displays PM32 OK at B800:0000.
        .386p
        .model small
        .stack 256

        .data
gdt     label byte
        db 8 dup (0)
codeDesc label byte
        dw 0FFFFh, 0
        db 0, 09Ah
        dw 00C0h
dataDesc label byte
        dw 3, 0
        db 10h, 092h
        dw 0040h
realDataDesc label byte
        dw 0FFFFh, 0
        db 0, 092h
        dw 0040h
stackDesc label byte
        dw 0FFFFh, 0
        db 0, 092h
        dw 0040h
videoDesc label byte
        dw 0FFFFh, 8000h
        db 0Bh, 092h
        dw 0040h
tssADesc label byte
        dw 67h, 0
        db 0, 089h
        dw 0
tssBDesc label byte
        dw 67h, 0
        db 0, 089h
        dw 0
gdtEnd  label byte

gdtr    dw gdtEnd-gdt-1, 0
        dd 0
idt     db 13*8 dup (0)
gpGate  db 8 dup (0)
idtEnd  label byte
idtr    dw idtEnd-idt-1, 0
        dd 0
task2Done dw 0
gpSeen    dw 0
tssA      db 104 dup (0)
tssB      db 104 dup (0)
stackArea db 256 dup (0)
stackTop  label byte
task2Stack db 128 dup (0)
task2StackTop label byte

realcode segment word public 'CODE' use16
        assume  cs:realcode
start:
        mov     ax, @data
        mov     ds, ax
        mov     es, ax
        cli

; Fill descriptor bases from their real-mode segment registers.
        mov     ax, seg pmcode
        mov     dx, ax
        mov     cl, 12
        shr     dx, cl
        mov     cl, 4
        shl     ax, cl
        mov     word ptr codeDesc+2, ax
        mov     byte ptr codeDesc+4, dl

        mov     ax, ds
        mov     dx, ax
        mov     cl, 12
        shr     dx, cl
        mov     cl, 4
        shl     ax, cl
        mov     word ptr realDataDesc+2, ax
        mov     byte ptr realDataDesc+4, dl
        mov     word ptr stackDesc+2, ax
        mov     byte ptr stackDesc+4, dl
        mov     cx, ax
        mov     bx, dx
        add     ax, offset tssA
        adc     dx, 0
        mov     word ptr tssADesc+2, ax
        mov     byte ptr tssADesc+4, dl
        mov     ax, cx
        mov     dx, bx
        add     ax, offset tssB
        adc     dx, 0
        mov     word ptr tssBDesc+2, ax
        mov     byte ptr tssBDesc+4, dl

; Install physical GDT and IDT addresses.
        mov     ax, ds
        mov     dx, ax
        mov     cl, 12
        shr     dx, cl
        mov     cl, 4
        shl     ax, cl
        add     ax, offset gdt
        adc     dx, 0
        mov     word ptr gdtr+2, ax
        mov     word ptr gdtr+4, dx
        mov     ax, ds
        mov     dx, ax
        mov     cl, 12
        shr     dx, cl
        mov     cl, 4
        shl     ax, cl
        add     ax, offset idt
        adc     dx, 0
        mov     word ptr idtr+2, ax
        mov     word ptr idtr+4, dx
        mov     word ptr gpGate, offset gp_fault
        mov     word ptr gpGate+2, 8
        mov     byte ptr gpGate+5, 08Eh
        lgdt    fword ptr gdtr
        lidt    fword ptr idtr

; A20 enable through the fast gate; the test bus keeps port I/O ready.
        in      al, 92h
        or      al, 2
        out     92h, al

; Initialize the target 32-bit TSS.
        mov     dword ptr tssB+28, 0
        mov     dword ptr tssB+32, offset task2_start
        mov     dword ptr tssB+36, 2
        mov     dword ptr tssB+56, offset task2StackTop
        mov     word ptr tssB+72, 18h
        mov     word ptr tssB+76, 8
        mov     word ptr tssB+80, 18h
        mov     word ptr tssB+84, 18h
        mov     word ptr tssB+102, 68h

        xor     eax, eax
        smsw    ax
        or      eax, 1
        mov     cr0, eax
        db      66h, 0EAh
        dd      offset pm_entry
        dw      8

realcode ends

pmcode segment word public 'CODE' use32
        assume  cs:pmcode
pm_entry:
        mov     ax, 18h
        mov     ds, ax
        mov     es, ax
        mov     ax, 20h
        mov     ss, ax
        mov     esp, offset stackTop

; Verify writable memory above 1 MiB and then take/recover from #GP at limit+1.
        mov     ax, 10h
        mov     ds, ax
        mov     dword ptr ds:[0], 32334D50h
        cmp     dword ptr ds:[0], 32334D50h
        jne     fail
        mov     al, byte ptr ds:[4]
exception_resume:
        mov     ax, 18h
        mov     ds, ax
        cmp     word ptr gpSeen, 1
        jne     fail
; Enter a nested 32-bit task and return through the backlink with IRET.
        mov     ax, 30h
        ltr     ax
        db      9Ah
        dd      0
        dw      38h
        cmp     word ptr task2Done, 1
        jne     fail

        mov     ax, 28h
        mov     es, ax
        mov     word ptr es:[0], 02F50h
        mov     word ptr es:[2], 02F4Dh
        mov     word ptr es:[4], 02F33h
        mov     word ptr es:[6], 02F32h
        mov     word ptr es:[8], 02F20h
        mov     word ptr es:[10], 02F4Fh
        mov     word ptr es:[12], 02F4Bh
halt_ok:
        hlt
        jmp     halt_ok

fail:
        mov     ax, 28h
        mov     es, ax
        mov     word ptr es:[0], 02F46h
        mov     word ptr es:[2], 02F41h
        mov     word ptr es:[4], 02F49h
        mov     word ptr es:[6], 02F4Ch
halt_fail:
        hlt
        jmp     halt_fail

gp_fault:
        mov     word ptr es:[gpSeen], 1
        mov     dword ptr ss:[esp+4], offset exception_resume
        add     esp, 4
        iretd

task2_start:
        mov     ax, 18h
        mov     ds, ax
        mov     word ptr task2Done, 1
        iretd

pmcode ends
        end     start
