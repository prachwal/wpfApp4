; =============================================================================
; WPFMWIN.ASM - Windows 3.1 Virtual Absolute Mouse Driver (16-bit NE DLL)
; Build with -dCPU_LEVEL=286 or -dCPU_LEVEL=386
; =============================================================================

IFDEF CPU_386
.386
ELSE
.286
ENDIF

VMM_BASE        equ 0310h
VMM_STATUS      equ 0310h
VMM_X_LO        equ 0311h
VMM_X_HI        equ 0312h
VMM_Y_LO        equ 0313h
VMM_Y_HI        equ 0314h
VMM_BUTTONS     equ 0315h
VMM_SIG0        equ 0316h       ; 'W' (0x57)
VMM_SIG1        equ 0317h       ; 'M' (0x4D)

MOUSE_VEC       equ 74h         ; IRQ 12 -> slave PIC vector 74h

SF_MOVEMENT     equ 0001h
SF_B1_DOWN      equ 0002h
SF_B1_UP        equ 0004h
SF_B2_DOWN      equ 0008h
SF_B2_UP        equ 0010h
SF_ABSOLUTE     equ 8000h

DGROUP GROUP _DATA

_DATA SEGMENT WORD PUBLIC 'DATA' USE16
    event_proc_off  dw 0
    event_proc_seg  dw 0
    old_int74_off   dw 0
    old_int74_seg   dw 0
    is_enabled      db 0
    prev_buttons    db 0
    prev_x          dw 0FFFFh
    prev_y          dw 0FFFFh
_DATA ENDS

_TEXT SEGMENT WORD PUBLIC 'CODE' USE16
    ASSUME cs:_TEXT, ds:DGROUP

PUBLIC LibEntry
LibEntry PROC FAR
    mov     ax, 1
    retf
LibEntry ENDP

PUBLIC GetSetMouseData
GetSetMouseData PROC FAR
    xor     ax, ax
    retf
GetSetMouseData ENDP

PUBLIC CplApplet
CplApplet PROC FAR
    xor     ax, ax
    retf
CplApplet ENDP

PUBLIC PowerEventProc
PowerEventProc PROC FAR
    xor     ax, ax
    retf
PowerEventProc ENDP

PUBLIC WEP
WEP PROC FAR
    mov     ax, 1
    retf    2
WEP ENDP

PUBLIC Inquire
Inquire PROC FAR
    push    bp
    mov     bp, sp
    push    di
    push    es
    push    ds

    mov     ax, DGROUP
    mov     ds, ax

    les     di, dword ptr [bp+6]

    mov     dx, VMM_SIG0
    in      al, dx
    cmp     al, 'W'
    jne     short inq_not_found
    mov     dx, VMM_SIG1
    in      al, dx
    cmp     al, 'M'
    jne     short inq_not_found

    mov     byte ptr es:[di+0], 1
    jmp     short inq_fill_rest

inq_not_found:
    mov     byte ptr es:[di+0], 0

inq_fill_rest:
    mov     byte ptr es:[di+1], 0
    mov     word ptr es:[di+2], 2
    mov     word ptr es:[di+4], 60
    mov     word ptr es:[di+6], 0
    mov     word ptr es:[di+8], 0
    mov     word ptr es:[di+10], 0
    mov     word ptr es:[di+12], 0

    mov     ax, 14

    pop     ds
    pop     es
    pop     di
    pop     bp
    retf    4
Inquire ENDP

PUBLIC Enable
Enable PROC FAR
    push    bp
    mov     bp, sp
    push    ds
    push    es
    push    bx
    push    dx

    mov     ax, DGROUP
    mov     ds, ax

    mov     ax, word ptr [bp+6]
    mov     word ptr [event_proc_off], ax
    mov     ax, word ptr [bp+8]
    mov     word ptr [event_proc_seg], ax

    cmp     byte ptr [is_enabled], 0
    jne     short ena_done

    mov     dx, VMM_SIG0
    in      al, dx
    cmp     al, 'W'
    jne     short ena_done
    mov     dx, VMM_SIG1
    in      al, dx
    cmp     al, 'M'
    jne     short ena_done

    mov     ax, 3500h + MOUSE_VEC
    int     21h
    mov     word ptr [old_int74_off], bx
    mov     word ptr [old_int74_seg], es

    push    ds
    push    cs
    pop     ds
    mov     dx, offset irq12_isr
    mov     ax, 2500h + MOUSE_VEC
    int     21h
    pop     ds

    in      al, 0A1h
    and     al, 0EFh
    out     0A1h, al

    in      al, 021h
    and     al, 0FBh
    out     021h, al

    mov     byte ptr [prev_buttons], 0
    mov     word ptr [prev_x], 0FFFFh
    mov     word ptr [prev_y], 0FFFFh
    mov     byte ptr [is_enabled], 1

    mov     dx, VMM_STATUS
    mov     al, 1
    out     dx, al

ena_done:
    pop     dx
    pop     bx
    pop     es
    pop     ds
    pop     bp
    retf    4
Enable ENDP

PUBLIC Disable
Disable PROC FAR
    push    ds
    push    dx

    mov     ax, DGROUP
    mov     ds, ax

    cmp     byte ptr [is_enabled], 0
    je      short dis_done

    mov     dx, VMM_STATUS
    xor     al, al
    out     dx, al

    push    ds
    mov     dx, word ptr [old_int74_off]
    mov     ax, word ptr [old_int74_seg]
    mov     ds, ax
    mov     ax, 2500h + MOUSE_VEC
    int     21h
    pop     ds

    mov     byte ptr [is_enabled], 0

dis_done:
    pop     dx
    pop     ds
    retf
Disable ENDP

PUBLIC MouseGetIntVect
MouseGetIntVect PROC FAR
    mov     ax, MOUSE_VEC
    retf
MouseGetIntVect ENDP

irq12_isr PROC FAR
IFDEF CPU_386
    pusha
ELSE
    push    ax
    push    bx
    push    cx
    push    dx
    push    si
    push    di
ENDIF
    push    ds
    push    es

    mov     ax, DGROUP
    mov     ds, ax

    mov     dx, VMM_STATUS
    in      al, dx
    test    al, 01h
    jnz     short isr_present
    jmp     isr_eoi
isr_present:

    mov     dx, VMM_X_HI
    in      al, dx
    mov     bh, al
    mov     dx, VMM_X_LO
    in      al, dx
    mov     bl, al

    mov     dx, VMM_Y_HI
    in      al, dx
    mov     ch, al
    mov     dx, VMM_Y_LO
    in      al, dx
    mov     cl, al

    mov     dx, VMM_BUTTONS
    in      al, dx
    and     al, 03h

    push    ax
    mov     al, 20h
    out     0A0h, al
    out     020h, al
    pop     ax

    xor     si, si

    cmp     bx, word ptr [prev_x]
    jne     short isr_moved
    cmp     cx, word ptr [prev_y]
    je      short isr_check_buttons
isr_moved:
    or      si, SF_MOVEMENT
    mov     word ptr [prev_x], bx
    mov     word ptr [prev_y], cx

isr_check_buttons:
    mov     ah, byte ptr [prev_buttons]
    mov     byte ptr [prev_buttons], al
    xor     ah, al
    jz      short isr_dispatch

    test    ah, 01h
    jz      short isr_check_b2
    test    al, 01h
    jnz     short isr_b1_down
    or      si, SF_B1_UP
    jmp     short isr_check_b2
isr_b1_down:
    or      si, SF_B1_DOWN

isr_check_b2:
    test    ah, 02h
    jz      short isr_dispatch
    test    al, 02h
    jnz     short isr_b2_down
    or      si, SF_B2_UP
    jmp     short isr_dispatch
isr_b2_down:
    or      si, SF_B2_DOWN

isr_dispatch:
    test    si, si
    jz      short isr_exit

    cmp     word ptr [event_proc_seg], 0
    je      short isr_exit

    mov     ax, si
    or      ax, SF_ABSOLUTE
    mov     dx, 2
    xor     si, si
    xor     di, di
    call    dword ptr [event_proc_off]
    jmp     short isr_exit

isr_eoi:
    mov     al, 20h
    out     0A0h, al
    out     020h, al

isr_exit:
    pop     es
    pop     ds
IFDEF CPU_386
    popa
ELSE
    pop     di
    pop     si
    pop     dx
    pop     cx
    pop     bx
    pop     ax
ENDIF
    iret
irq12_isr ENDP

_TEXT ENDS

END LibEntry
