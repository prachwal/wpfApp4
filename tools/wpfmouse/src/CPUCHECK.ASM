; =============================================================================
; CPUCHECK.ASM - Detects 8086/8088 (exit 1), 80286 (exit 2), or 80386+ (exit 3)
; =============================================================================
.MODEL TINY
.8086
.CODE
    org 100h

start:
    pushf
    pop     ax
    mov     cx, ax
    and     ax, 0FFFh           ; try clearing bits 12..15
    push    ax
    popf
    pushf
    pop     ax
    and     ax, 0F000h
    cmp     ax, 0F000h
    je      short is_8086       ; bits 12..15 stuck at 1 -> 8086/8088

    mov     ax, cx
    or      ax, 7000h           ; try setting IOPL/NT (bits 12..14)
    push    ax
    popf
    pushf
    pop     ax
    push    cx
    popf                        ; restore original flags
    test    ax, 7000h
    jz      short is_286        ; bits 12..14 stuck at 0 -> 80286

    mov     dx, offset msg_386
    mov     bl, 3
    jmp     short done

is_286:
    push    cx
    popf
    mov     dx, offset msg_286
    mov     bl, 2
    jmp     short done

is_8086:
    push    cx
    popf
    mov     dx, offset msg_8086
    mov     bl, 1

done:
    mov     ah, 09h
    int     21h
    mov     al, bl
    mov     ah, 4Ch
    int     21h

msg_8086 db 'Detected CPU: 8086/8088', 13, 10, '$'
msg_286  db 'Detected CPU: 80286', 13, 10, '$'
msg_386  db 'Detected CPU: 80386+', 13, 10, '$'

END start
