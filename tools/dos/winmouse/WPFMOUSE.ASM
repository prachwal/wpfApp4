; =============================================================================
; WPFMOUSE.ASM - Windows 3.1 Virtual Absolute Mouse Driver (16-bit NE DLL)
; Talks to WpfApp4 VirtualAbsoluteMouse on I/O ports 0x310..0x317, IRQ 12 (INT 74h)
; Exports (Windows 3.1 DDK ordinals):
;   @1 Inquire
;   @2 Enable
;   @3 Disable
;   @4 MouseGetIntVect
;   @5 WEP
; =============================================================================

.286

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

_DATA SEGMENT WORD PUBLIC 'DATA'
    event_proc_off  dw 0
    event_proc_seg  dw 0
    old_int74_off   dw 0
    old_int74_seg   dw 0
    is_enabled      db 0
    prev_buttons    db 0
    prev_x          dw 0FFFFh
    prev_y          dw 0FFFFh
_DATA ENDS

_TEXT SEGMENT WORD PUBLIC 'CODE'
    ASSUME cs:_TEXT, ds:DGROUP

; -----------------------------------------------------------------------------
; LibMain / DLL entry point (returns AX = 1)
; -----------------------------------------------------------------------------
PUBLIC LibEntry
LibEntry PROC FAR
    mov     ax, 1
    retf
LibEntry ENDP

; -----------------------------------------------------------------------------
; @5 GetSetMouseData / @6 CplApplet / @7 PowerEventProc (Windows 3.11 stubs)
; -----------------------------------------------------------------------------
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

; -----------------------------------------------------------------------------
; @8 WEP(WORD bSystemExit) -> WORD FAR PASCAL
; -----------------------------------------------------------------------------
PUBLIC WEP
WEP PROC FAR
    mov     ax, 1
    retf    2
WEP ENDP

; -----------------------------------------------------------------------------
; @1 Inquire(LPMOUSEINFO lpMouseInfo) -> WORD FAR PASCAL
; Returns size of MOUSEINFO (14 bytes).
; -----------------------------------------------------------------------------
PUBLIC Inquire
Inquire PROC FAR
    push    bp
    mov     bp, sp
    push    di
    push    es
    push    ds

    mov     ax, DGROUP
    mov     ds, ax

    les     di, dword ptr [bp+6]    ; es:di = lpMouseInfo

    ; Probe virtual mouse signature 'W', 'M' at 0x316..0x317
    mov     dx, VMM_SIG0
    in      al, dx
    cmp     al, 'W'
    jne     short inq_not_found
    mov     dx, VMM_SIG1
    in      al, dx
    cmp     al, 'M'
    jne     short inq_not_found

    mov     byte ptr es:[di+0], 1       ; msExist = 1
    jmp     short inq_fill_rest

inq_not_found:
    mov     byte ptr es:[di+0], 0       ; msExist = 0

inq_fill_rest:
    mov     byte ptr es:[di+1], 0       ; msRelative = 0 (absolute pointing device)
    mov     word ptr es:[di+2], 2       ; msNumButtons = 2
    mov     word ptr es:[di+4], 60      ; msRate = 60 Hz
    mov     word ptr es:[di+6], 0       ; msXThreshold = 0
    mov     word ptr es:[di+8], 0       ; msYThreshold = 0
    mov     word ptr es:[di+10], 0      ; msXRes = 0
    mov     word ptr es:[di+12], 0      ; msYRes = 0

    mov     ax, 14                      ; sizeof(MOUSEINFO)

    pop     ds
    pop     es
    pop     di
    pop     bp
    retf    4
Inquire ENDP

; -----------------------------------------------------------------------------
; @2 Enable(LPFN_MOUSEEVENT lpEventProc) -> VOID FAR PASCAL
; -----------------------------------------------------------------------------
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

    ; Save lpEventProc
    mov     ax, word ptr [bp+6]
    mov     word ptr [event_proc_off], ax
    mov     ax, word ptr [bp+8]
    mov     word ptr [event_proc_seg], ax

    cmp     byte ptr [is_enabled], 0
    jne     short ena_done

    ; Probe signature
    mov     dx, VMM_SIG0
    in      al, dx
    cmp     al, 'W'
    jne     short ena_done
    mov     dx, VMM_SIG1
    in      al, dx
    cmp     al, 'M'
    jne     short ena_done

    ; Save old INT 74h vector
    mov     ax, 3500h + MOUSE_VEC
    int     21h
    mov     word ptr [old_int74_off], bx
    mov     word ptr [old_int74_seg], es

    ; Hook INT 74h -> irq12_isr
    push    ds
    push    cs
    pop     ds
    mov     dx, offset irq12_isr
    mov     ax, 2500h + MOUSE_VEC
    int     21h
    pop     ds

    ; Unmask IRQ 12 (slave PIC bit 4) and IRQ 2 cascade (master PIC bit 2)
    in      al, 0A1h
    and     al, 0EFh
    out     0A1h, al

    in      al, 021h
    and     al, 0FBh
    out     021h, al

    ; Reset cached state and enable virtual mouse IRQ (port 0x310 = 1)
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

; -----------------------------------------------------------------------------
; @3 Disable(VOID) -> VOID FAR PASCAL
; -----------------------------------------------------------------------------
PUBLIC Disable
Disable PROC FAR
    push    ds
    push    dx

    mov     ax, DGROUP
    mov     ds, ax

    cmp     byte ptr [is_enabled], 0
    je      short dis_done

    ; Disable virtual mouse IRQ
    mov     dx, VMM_STATUS
    xor     al, al
    out     dx, al

    ; Restore old INT 74h vector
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

; -----------------------------------------------------------------------------
; @4 MouseGetIntVect(VOID) -> WORD FAR PASCAL
; -----------------------------------------------------------------------------
PUBLIC MouseGetIntVect
MouseGetIntVect PROC FAR
    mov     ax, MOUSE_VEC
    retf
MouseGetIntVect ENDP

; -----------------------------------------------------------------------------
; Hardware ISR for IRQ 12 (INT 74h)
; -----------------------------------------------------------------------------
irq12_isr PROC FAR
    push    ax
    push    bx
    push    cx
    push    dx
    push    si
    push    di
    push    ds
    push    es

    mov     ax, DGROUP
    mov     ds, ax

    ; Latch snapshot by reading status port 0x310
    mov     dx, VMM_STATUS
    in      al, dx
    test    al, 01h
    jnz     short isr_present
    jmp     isr_eoi
isr_present:

    ; Read X (BX)
    mov     dx, VMM_X_HI
    in      al, dx
    mov     bh, al
    mov     dx, VMM_X_LO
    in      al, dx
    mov     bl, al

    ; Read Y (CX)
    mov     dx, VMM_Y_HI
    in      al, dx
    mov     ch, al
    mov     dx, VMM_Y_LO
    in      al, dx
    mov     cl, al

    ; Read Buttons (AL)
    mov     dx, VMM_BUTTONS
    in      al, dx
    and     al, 03h                 ; bit 0 = left, bit 1 = right

    ; Send EOI to slave PIC (0xA0) and master PIC (0x20)
    push    ax
    mov     al, 20h
    out     0A0h, al
    out     020h, al
    pop     ax

    ; Build Windows 3.1 event_proc flags in SI temporarily, then move to AX
    xor     si, si                  ; flags = 0

    ; Check movement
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
    xor     ah, al                  ; ah = changed button bits
    jz      short isr_dispatch

    ; Button 1 (Left, bit 0)
    test    ah, 01h
    jz      short isr_check_b2
    test    al, 01h
    jnz     short isr_b1_down
    or      si, SF_B1_UP
    jmp     short isr_check_b2
isr_b1_down:
    or      si, SF_B1_DOWN

isr_check_b2:
    ; Button 2 (Right, bit 1)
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
    mov     dx, 2                   ; number of buttons
    xor     si, si                  ; extra info low
    xor     di, di                  ; extra info high
    call    dword ptr [event_proc_off]
    jmp     short isr_exit

isr_eoi:
    mov     al, 20h
    out     0A0h, al
    out     020h, al

isr_exit:
    pop     es
    pop     ds
    pop     di
    pop     si
    pop     dx
    pop     cx
    pop     bx
    pop     ax
    iret
irq12_isr ENDP

_TEXT ENDS

END LibEntry
