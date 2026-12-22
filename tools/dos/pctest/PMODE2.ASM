; PMODE2.ASM - 80286 task-gate acceptance program for IBM PC/AT.
; Open Watcom WASM syntax; builds as a small DOS EXE.
; CALLs a second 286 task through a task gate. The second task records a
; shared-memory result and IRETs through its backlink to the first task.
; Success is shown as "PM2 OK" in color text memory.

        .286p
        .model small
        .stack 256

        .data
gdt     label byte
        db 8 dup (0)               ; null descriptor
codeDesc label byte
        dw 0FFFFh
        dw 0
        db 0, 09Ah                 ; 16-bit code, present, ring 0
        dw 0
dataDesc label byte
        dw 0FFFFh
        dw 0
        db 0, 092h                 ; writable data, present, ring 0
        dw 0
videoDesc label byte
        dw 0FFFFh
        dw 8000h
        db 0Bh, 092h               ; B8000 color text memory
        dw 0
stackDesc label byte
        dw 0FFFFh
        dw 0
        db 0, 092h                 ; DOS stack segment, ring 0
        dw 0
tssADesc label byte
        dw 2Bh
        dw 0
        db 0, 081h                 ; available 286 TSS (LTR marks it busy)
        dw 0
tssBDesc label byte
        dw 2Bh
        dw 0
        db 0, 081h                 ; available 286 TSS
        dw 0
taskGate label byte
        dw 0
        dw 30h                     ; TSS B selector
        db 0, 085h                 ; present, ring-0 286 task gate
        dw 0
gdtEnd  label byte

gdtr    dw gdtEnd - gdt - 1
        dw 0
        db 0, 0
taskGatePtr dw 0, 38h             ; far CALL pointer to task gate
task2Done dw 0
tssA    db 44 dup (0)
tssB    label byte
        dw 0                       ; backlink
        dw 0, 0                     ; SP0, SS0
        dw 0, 0                     ; SP1, SS1
        dw 0, 0                     ; SP2, SS2
        dw offset task2_start       ; IP
        dw 2                        ; FLAGS
        dw 0, 0, 0, 0              ; AX, CX, DX, BX
        dw offset task2StackEnd     ; SP
        dw 0, 0, 0                 ; BP, SI, DI
        dw 18h                      ; ES: video
        dw 8                        ; CS: code
        dw 20h                      ; SS: stack
        dw 10h                      ; DS: data
        dw 0                        ; LDTR
task2Stack db 128 dup (0)
task2StackEnd label byte

        .code
start:
        mov     ax, @data
        mov     ds, ax
        mov     es, ax
        cli

; Fill the physical code-segment base from the DOS load segment.
        mov     ax, cs
        mov     dx, ax
        mov     cl, 12
        shr     dx, cl
        mov     cl, 4
        shl     ax, cl
        mov     word ptr codeDesc+2, ax
        mov     byte ptr codeDesc+4, dl

; Fill the physical data-segment base and the two TSS descriptor bases.
        mov     ax, ds
        mov     dx, ax
        mov     cl, 12
        shr     dx, cl
        mov     cl, 4
        shl     ax, cl
        mov     word ptr dataDesc+2, ax
        mov     byte ptr dataDesc+4, dl
        add     ax, offset tssA
        adc     dx, 0
        mov     word ptr tssADesc+2, ax
        mov     byte ptr tssADesc+4, dl
        mov     ax, ds
        mov     dx, ax
        mov     cl, 12
        shr     dx, cl
        mov     cl, 4
        shl     ax, cl
        add     ax, offset tssB
        adc     dx, 0
        mov     word ptr tssBDesc+2, ax
        mov     byte ptr tssBDesc+4, dl

; Fill the physical DOS stack base.
        mov     ax, ss
        mov     dx, ax
        mov     cl, 12
        shr     dx, cl
        mov     cl, 4
        shl     ax, cl
        mov     word ptr stackDesc+2, ax
        mov     byte ptr stackDesc+4, dl

; Build the physical GDT base from DS:offset.
        mov     ax, ds
        mov     dx, ax
        mov     cl, 12
        shr     dx, cl
        mov     cl, 4
        shl     ax, cl
        add     ax, offset gdt
        adc     dx, 0
        mov     word ptr gdtr+2, ax
        mov     byte ptr gdtr+4, dl
        lgdt    fword ptr gdtr

; Enable PE and far-jump to reload the protected code cache.
        smsw    ax
        or      ax, 1
        lmsw    ax
        db      0EAh
        dw      offset pm_entry
        dw      8

pm_entry:
        mov     ax, 10h
        mov     ds, ax
        mov     ax, 18h
        mov     es, ax
        mov     ax, 20h
        mov     ss, ax
        mov     ax, 28h
        ltr     ax

; The task gate enters task B. Its IRET returns to this instruction stream.
        db      0FFh, 01Eh          ; CALL FAR [disp16]
        dw      offset taskGatePtr

        cmp     word ptr ds:[task2Done], 1
        jne     pm_fail
        mov     word ptr es:[0], 02F50h ; P
        mov     word ptr es:[2], 02F4Dh ; M
        mov     word ptr es:[4], 02F32h ; 2
        mov     word ptr es:[6], 02F20h ; space
        mov     word ptr es:[8], 02F4Fh ; O
        mov     word ptr es:[10], 02F4Bh ; K
pm_ok_halt:
        hlt
        jmp     short pm_ok_halt

pm_fail:
        mov     word ptr es:[0], 02F46h ; F
        mov     word ptr es:[2], 02F41h ; A
        mov     word ptr es:[4], 02F49h ; I
        mov     word ptr es:[6], 02F4Ch ; L
        hlt
        jmp     short pm_fail

task2_start:
        mov     ax, 10h
        mov     ds, ax
        mov     ax, 18h
        mov     es, ax
        mov     word ptr ds:[task2Done], 1
        iret                            ; NT returns through task B's backlink.

        end     start
