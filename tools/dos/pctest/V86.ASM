; 80386 virtual-8086 acceptance program. Success displays V86 OK at B800:0000.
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
        dw 0FFFFh, 0
        db 0, 092h
        dw 00C0h
tssDesc label byte
        dw 0100h, 0
        db 0, 089h
        dw 0
videoDesc label byte
        dw 0FFFFh, 8000h
        db 0Bh, 092h
        dw 0040h
gdtEnd  label byte
gdtr    dw gdtEnd-gdt-1, 0
        dd 0
idt     db 32*8 dup (0)
idtr    dw 32*8-1, 0
        dd 0
tss     db 257 dup (0)
ring0Stack db 512 dup (0)
ring0StackTop label byte
v86Cs   dw 0
v86Data dw 0
intSeen dd 0
gpCount dd 0
gpBad dd 0
okText db 'V86 OK'
failIntText db 'I FAIL'
failGpText db 'G FAIL'

realcode segment word public 'CODE' use16
        assume cs:realcode
start:
        mov     ax, @data
        mov     ds, ax
        cli
        mov     ax, cs
        mov     v86Cs, ax
        mov     ax, ds
        mov     v86Data, ax

        mov     ax, ds
        mov     dx, ax
        mov     cl, 12
        shr     dx, cl
        mov     cl, 4
        shl     ax, cl
        mov     word ptr dataDesc+2, ax
        mov     byte ptr dataDesc+4, dl
        add     ax, offset tss
        adc     dx, 0
        mov     word ptr tssDesc+2, ax
        mov     byte ptr tssDesc+4, dl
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

        mov     word ptr idt+13*8, offset gp_handler
        mov     word ptr idt+13*8+2, 8
        mov     byte ptr idt+13*8+5, 08Eh
        mov     word ptr idt+30*8, offset int_handler
        mov     word ptr idt+30*8+2, 8
        mov     byte ptr idt+30*8+5, 0EEh
        mov     word ptr idt+31*8, offset exit_handler
        mov     word ptr idt+31*8+2, 8
        mov     byte ptr idt+31*8+5, 0EEh
        lgdt    fword ptr gdtr
        lidt    fword ptr idtr

; Make ring-zero interrupt stack and deny port 80h through the TSS bitmap.
        mov     eax, offset ring0StackTop
        mov     dword ptr tss+4, eax
        mov     word ptr tss+8, 10h
        mov     word ptr tss+102, 68h
        mov     byte ptr tss+78h, 1
        xor     eax, eax
        smsw    ax
        or      eax, 1
        mov     cr0, eax
        db      66h, 0EAh
        dd      offset pm_entry
        dw      8
v86_start:
        int     30
v86_cli:
        cli
v86_pushf:
        pushf
v86_in:
        in      al, 80h
        int     31
v86_after_exit:
        hlt
        jmp     v86_after_exit
realcode ends

pmcode segment word public 'CODE' use32
        assume cs:pmcode
pm_entry:
        mov     ax, 10h
        mov     ds, ax
        mov     es, ax
        mov     ss, ax
        mov     esp, offset ring0StackTop
        mov     ax, 18h
        ltr     ax

; IRET pops EIP, CS, EFLAGS, ESP, SS, ES, DS, FS and GS for VM=1.
        movzx   eax, word ptr v86Data
        push    eax
        push    eax
        push    eax
        push    eax
        push    6000h
        push    7000h
        push    20202h
        movzx   eax, word ptr v86Cs
        push    eax
        mov     eax, offset v86_start
        push    eax
        iretd

gp_handler:
        mov     ax, 10h
        mov     ds, ax
        inc     dword ptr gpCount
        cmp     dword ptr gpCount, 3
        jne     gp_skip_one
        cmp     dword ptr ss:[esp+4], offset v86_in
        je      gp_skip_in
        mov     dword ptr gpBad, 1
gp_skip_in:
        add     dword ptr ss:[esp+4], 2 ; IN AL,80h
        jmp     gp_resume
gp_skip_one:
        cmp     dword ptr gpCount, 1
        jne     gp_check_pushf
        cmp     dword ptr ss:[esp+4], offset v86_cli
        je      gp_advance
        mov     dword ptr gpBad, 1
        jmp     gp_advance
gp_check_pushf:
        cmp     dword ptr gpCount, 2
        jne     gp_mark_bad
        cmp     dword ptr ss:[esp+4], offset v86_pushf
        je      gp_advance
gp_mark_bad:
        mov     dword ptr gpBad, 1
gp_advance:
        inc     dword ptr ss:[esp+4] ; CLI then PUSHF
gp_resume:
        add     esp, 4 ; discard #GP error code
        iretd

int_handler:
        mov     ax, 10h
        mov     ds, ax
        inc     dword ptr intSeen
        iretd

exit_handler:
        mov     ax, 10h
        mov     ds, ax
        mov     dword ptr ss:[esp], offset pm_exit
        mov     dword ptr ss:[esp+4], 8
        and     dword ptr ss:[esp+8], 0FFFDFFFFh
        iretd

pm_exit:
        cmp     dword ptr intSeen, 1
        jne     fail
        cmp     dword ptr gpCount, 3
        jne     fail
        cmp     dword ptr gpBad, 0
        jne     fail
        mov     ax, 20h
        mov     es, ax
        mov     esi, offset okText
        xor     edi, edi
        mov     ecx, 6
        jmp     show_result
fail:
        mov     ax, 20h
        mov     es, ax
        xor     edi, edi
        cmp     dword ptr intSeen, 1
        jne     fail_int
        mov     esi, offset failGpText
        mov     ecx, 6
        jmp     show_result
fail_int:
        mov     esi, offset failIntText
        mov     ecx, 6
show_result:
        mov     al, byte ptr ds:[esi]
        mov     ah, 07h
        mov     word ptr es:[edi], ax
        inc     esi
        add     edi, 2
        dec     ecx
        jnz     show_result
        mov     al, byte ptr ds:[gpCount]
        add     al, '0'
        mov     ah, 07h
        mov     word ptr es:[12], ax
        hlt
        jmp     $-1
pmcode ends
        end start
