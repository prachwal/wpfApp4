; =============================================================================
; WPFMDOS.ASM - DOS INT 33h Virtual Absolute Mouse TSR Driver (.COM)
; Targets:
;   -dCPU_86  : 8086/8088 (XT/PS2-25/30: INT 1Ch polling + INT 74h)
;   -dCPU_286 : 80286     (AT/PS2-50/60: IRQ 12 / INT 74h, pusha/popa)
;   -dCPU_386 : 80386+    (386: IRQ 12 / INT 74h, 32-bit optimized)
; =============================================================================

.MODEL TINY
IFDEF CPU_386
.386
ELSE
IFDEF CPU_286
.286
ELSE
.8086
ENDIF
ENDIF

VMM_STATUS      equ 0310h
VMM_X_LO        equ 0311h
VMM_X_HI        equ 0312h
VMM_Y_LO        equ 0313h
VMM_Y_HI        equ 0314h
VMM_BUTTONS     equ 0315h
VMM_SIG0        equ 0316h       ; 'W'
VMM_SIG1        equ 0317h       ; 'M'

.CODE
    org 100h

start:
    jmp     install

; -----------------------------------------------------------------------------
; Resident data (in CS)
; -----------------------------------------------------------------------------
old_int33_off   dw 0
old_int33_seg   dw 0
old_int74_off   dw 0
old_int74_seg   dw 0
IFDEF CPU_86
old_int1c_off   dw 0
old_int1c_seg   dw 0
ENDIF

min_x           dw 0
max_x           dw 639
min_y           dw 0
max_y           dw 199
cur_x           dw 320
cur_y           dw 100
cur_buttons     db 0

mickey_dx       dw 0
mickey_dy       dw 0

cursor_count    dw -1
cursor_drawn    db 0
drawn_seg       dw 0B800h
drawn_off       dw 0
saved_cell      dw 0
and_mask        dw 77FFh
xor_mask        dw 7700h

press_cnt       dw 0, 0
press_x         dw 0, 0
press_y         dw 0, 0
rel_cnt         dw 0, 0
rel_x           dw 0, 0
rel_y           dw 0, 0

user_mask       dw 0
user_off        dw 0
user_seg        dw 0
in_callback     db 0

tsr_sig         db 'W', 'M'

; -----------------------------------------------------------------------------
; INT 33h Handler
; -----------------------------------------------------------------------------
int33_handler PROC FAR
    cli
    push    ds
    push    cs
    pop     ds

    cmp     ax, 0000h
    je      fn_reset
    cmp     ax, 0001h
    je      fn_show
    cmp     ax, 0002h
    je      fn_hide
    cmp     ax, 0003h
    je      fn_get_pos
    cmp     ax, 0004h
    je      fn_set_pos
    cmp     ax, 0005h
    je      fn_get_press
    cmp     ax, 0006h
    je      fn_get_rel
    cmp     ax, 0007h
    je      fn_set_x_range
    cmp     ax, 0008h
    je      fn_set_y_range
    cmp     ax, 000Ah
    je      fn_set_text_cursor
    cmp     ax, 000Bh
    je      fn_read_mickeys
    cmp     ax, 000Ch
    je      fn_set_callback
    cmp     ax, 0014h
    je      fn_swap_callback
    cmp     ax, 0021h
    je      fn_reset
    cmp     ax, 0024h
    je      fn_get_info

    pop     ds
    iret

fn_reset:
    call    erase_cursor
    mov     word ptr [min_x], 0
    mov     word ptr [max_x], 639
    mov     word ptr [min_y], 0
    mov     word ptr [max_y], 199
    mov     word ptr [cur_x], 320
    mov     word ptr [cur_y], 100
    mov     word ptr [cursor_count], -1
    mov     word ptr [and_mask], 77FFh
    mov     word ptr [xor_mask], 7700h
    mov     word ptr [user_mask], 0
    mov     word ptr [user_off], 0
    mov     word ptr [user_seg], 0
    mov     word ptr [mickey_dx], 0
    mov     word ptr [mickey_dy], 0
    mov     word ptr [press_cnt], 0
    mov     word ptr [press_cnt+2], 0
    mov     word ptr [rel_cnt], 0
    mov     word ptr [rel_cnt+2], 0
    push    dx
    mov     dx, VMM_STATUS
    mov     al, 1
    out     dx, al
    pop     dx
    mov     ax, 0FFFFh
    mov     bx, 2
    pop     ds
    iret

fn_show:
    cmp     word ptr [cursor_count], 0
    jge     short show_done
    inc     word ptr [cursor_count]
    cmp     word ptr [cursor_count], 0
    jne     short show_done
    call    draw_cursor
show_done:
    pop     ds
    iret

fn_hide:
    dec     word ptr [cursor_count]
    call    erase_cursor
    pop     ds
    iret

fn_get_pos:
    xor     bh, bh
    mov     bl, byte ptr [cur_buttons]
    mov     cx, word ptr [cur_x]
    mov     dx, word ptr [cur_y]
    pop     ds
    iret

fn_set_pos:
    call    erase_cursor
    cmp     cx, word ptr [min_x]
    jge     short sp_x_min_ok
    mov     cx, word ptr [min_x]
sp_x_min_ok:
    cmp     cx, word ptr [max_x]
    jle     short sp_x_max_ok
    mov     cx, word ptr [max_x]
sp_x_max_ok:
    cmp     dx, word ptr [min_y]
    jge     short sp_y_min_ok
    mov     dx, word ptr [min_y]
sp_y_min_ok:
    cmp     dx, word ptr [max_y]
    jle     short sp_y_max_ok
    mov     dx, word ptr [max_y]
sp_y_max_ok:
    mov     word ptr [cur_x], cx
    mov     word ptr [cur_y], dx
    cmp     word ptr [cursor_count], 0
    jne     short sp_done
    call    draw_cursor
sp_done:
    pop     ds
    iret

fn_get_press:
    xor     ah, ah
    mov     al, byte ptr [cur_buttons]
    cmp     bx, 1
    ja      short gp_invalid
    push    si
    mov     si, bx
    shl     si, 1
    mov     bx, word ptr [press_cnt + si]
    mov     cx, word ptr [press_x + si]
    mov     dx, word ptr [press_y + si]
    mov     word ptr [press_cnt + si], 0
    pop     si
    pop     ds
    iret
gp_invalid:
    xor     bx, bx
    xor     cx, cx
    xor     dx, dx
    pop     ds
    iret

fn_get_rel:
    xor     ah, ah
    mov     al, byte ptr [cur_buttons]
    cmp     bx, 1
    ja      short gp_invalid
    push    si
    mov     si, bx
    shl     si, 1
    mov     bx, word ptr [rel_cnt + si]
    mov     cx, word ptr [rel_x + si]
    mov     dx, word ptr [rel_y + si]
    mov     word ptr [rel_cnt + si], 0
    pop     si
    pop     ds
    iret

fn_set_x_range:
    cmp     cx, dx
    jle     short sxr_ok
    xchg    cx, dx
sxr_ok:
    mov     word ptr [min_x], cx
    mov     word ptr [max_x], dx
    pop     ds
    iret

fn_set_y_range:
    cmp     cx, dx
    jle     short syr_ok
    xchg    cx, dx
syr_ok:
    mov     word ptr [min_y], cx
    mov     word ptr [max_y], dx
    pop     ds
    iret

fn_set_text_cursor:
    cmp     bx, 0
    jne     short stc_done
    call    erase_cursor
    mov     word ptr [and_mask], cx
    mov     word ptr [xor_mask], dx
    cmp     word ptr [cursor_count], 0
    jne     short stc_done
    call    draw_cursor
stc_done:
    pop     ds
    iret

fn_read_mickeys:
    mov     cx, word ptr [mickey_dx]
    mov     dx, word ptr [mickey_dy]
    mov     word ptr [mickey_dx], 0
    mov     word ptr [mickey_dy], 0
    pop     ds
    iret

fn_set_callback:
    mov     word ptr [user_mask], cx
    mov     word ptr [user_off], dx
    mov     word ptr [user_seg], es
    pop     ds
    iret

fn_swap_callback:
    push    word ptr [user_mask]
    push    word ptr [user_off]
    push    word ptr [user_seg]
    mov     word ptr [user_mask], cx
    mov     word ptr [user_off], dx
    mov     word ptr [user_seg], es
    pop     es
    pop     dx
    pop     cx
    pop     ds
    iret

fn_get_info:
    mov     bx, 0820h
    mov     ch, 4
    mov     cl, 12
    pop     ds
    iret
int33_handler ENDP

; -----------------------------------------------------------------------------
; Text-mode software cursor helpers (DS = CS)
; -----------------------------------------------------------------------------
erase_cursor PROC NEAR
    cmp     byte ptr [cursor_drawn], 0
    je      short ec_done
    push    ax
    push    di
    push    es
    mov     es, word ptr [drawn_seg]
    mov     di, word ptr [drawn_off]
    mov     ax, word ptr [saved_cell]
    mov     es:[di], ax
    mov     byte ptr [cursor_drawn], 0
    pop     es
    pop     di
    pop     ax
ec_done:
    ret
erase_cursor ENDP

draw_cursor PROC NEAR
    cmp     word ptr [cursor_count], 0
    jne     dc_done
    cmp     byte ptr [cursor_drawn], 0
    jne     dc_done

    push    ax
    push    bx
    push    cx
    push    dx
    push    di
    push    es

    mov     ax, 0040h
    mov     es, ax
    mov     al, byte ptr es:[0049h]
    cmp     al, 3
    jbe     short dc_color_text
    cmp     al, 7
    je      short dc_mono_text
    jmp     dc_pop_done

dc_color_text:
    mov     word ptr [drawn_seg], 0B800h
    jmp     short dc_calc
dc_mono_text:
    mov     word ptr [drawn_seg], 0B000h

dc_calc:
    mov     bx, word ptr es:[004Ah]
    cmp     bx, 0
    je      dc_pop_done
    mov     di, word ptr es:[004Eh]

    mov     ax, word ptr [cur_y]
IFDEF CPU_86
    shr     ax, 1
    shr     ax, 1
    shr     ax, 1
ELSE
    shr     ax, 3
ENDIF
    mul     bx
    mov     cx, word ptr [cur_x]
IFDEF CPU_86
    shr     cx, 1
    shr     cx, 1
    shr     cx, 1
ELSE
    shr     cx, 3
ENDIF
    cmp     cx, bx
    jb      short dc_col_ok
    mov     cx, bx
    dec     cx
dc_col_ok:
    add     ax, cx
    shl     ax, 1
    add     di, ax
    mov     word ptr [drawn_off], di

    mov     es, word ptr [drawn_seg]
    mov     ax, es:[di]
    mov     word ptr [saved_cell], ax
    and     ax, word ptr [and_mask]
    xor     ax, word ptr [xor_mask]
    mov     es:[di], ax
    mov     byte ptr [cursor_drawn], 1

dc_pop_done:
    pop     es
    pop     di
    pop     dx
    pop     cx
    pop     bx
    pop     ax
dc_done:
    ret
draw_cursor ENDP

; -----------------------------------------------------------------------------
; Poll & update from virtual mouse (called by IRQ 12 or INT 1Ch)
; Assumes DS = CS, registers saved by caller
; -----------------------------------------------------------------------------
process_vmm_update PROC NEAR
    mov     dx, VMM_X_HI
    in      al, dx
    mov     bh, al
    mov     dx, VMM_X_LO
    in      al, dx
    mov     bl, al                  ; BX = raw_x (0..65535)

    mov     dx, VMM_Y_HI
    in      al, dx
    mov     ch, al
    mov     dx, VMM_Y_LO
    in      al, dx
    mov     cl, al                  ; CX = raw_y (0..65535)

    mov     dx, VMM_BUTTONS
    in      al, dx
    and     al, 03h                 ; AL = new_buttons

    push    ax                      ; save new_buttons

IFDEF CPU_386
    movzx   eax, word ptr [max_x]
    movzx   edx, word ptr [min_x]
    sub     eax, edx
    inc     eax
    movzx   ebx, bx
    imul    eax, ebx
    shr     eax, 16
    add     eax, edx
    mov     bx, ax

    movzx   eax, word ptr [max_y]
    movzx   edx, word ptr [min_y]
    sub     eax, edx
    inc     eax
    movzx   ecx, cx
    imul    eax, ecx
    shr     eax, 16
    add     eax, edx
    mov     cx, ax
ELSE
    mov     ax, word ptr [max_x]
    sub     ax, word ptr [min_x]
    inc     ax
    mul     bx
    add     dx, word ptr [min_x]
    mov     bx, dx

    mov     ax, word ptr [max_y]
    sub     ax, word ptr [min_y]
    inc     ax
    mul     cx
    add     dx, word ptr [min_y]
    mov     cx, dx
ENDIF

    pop     ax                      ; AL = new_buttons

    xor     si, si

    mov     dx, bx
    sub     dx, word ptr [cur_x]
    add     word ptr [mickey_dx], dx
    mov     dx, cx
    sub     dx, word ptr [cur_y]
    add     word ptr [mickey_dy], dx

    cmp     bx, word ptr [cur_x]
    jne     short dos_moved
    cmp     cx, word ptr [cur_y]
    je      short dos_chk_btn
dos_moved:
    or      si, 0001h

dos_chk_btn:
    mov     ah, byte ptr [cur_buttons]
    xor     ah, al
    jz      short dos_apply

    test    ah, 01h
    jz      short dos_chk_r
    test    al, 01h
    jnz     short dos_l_down
    or      si, 0004h
    inc     word ptr [rel_cnt]
    mov     word ptr [rel_x], bx
    mov     word ptr [rel_y], cx
    jmp     short dos_chk_r
dos_l_down:
    or      si, 0002h
    inc     word ptr [press_cnt]
    mov     word ptr [press_x], bx
    mov     word ptr [press_y], cx

dos_chk_r:
    test    ah, 02h
    jz      short dos_apply
    test    al, 02h
    jnz     short dos_r_down
    or      si, 0010h
    inc     word ptr [rel_cnt+2]
    mov     word ptr [rel_x+2], bx
    mov     word ptr [rel_y+2], cx
    jmp     short dos_apply
dos_r_down:
    or      si, 0008h
    inc     word ptr [press_cnt+2]
    mov     word ptr [press_x+2], bx
    mov     word ptr [press_y+2], cx

dos_apply:
    test    si, 0001h
    jz      short dos_no_redraw
    call    erase_cursor
    mov     word ptr [cur_x], bx
    mov     word ptr [cur_y], cx
    mov     byte ptr [cur_buttons], al
    cmp     word ptr [cursor_count], 0
    jne     short dos_cb
    call    draw_cursor
    jmp     short dos_cb

dos_no_redraw:
    mov     byte ptr [cur_buttons], al

dos_cb:
    test    si, word ptr [user_mask]
    jz      short dos_done
    cmp     byte ptr [in_callback], 0
    jne     short dos_done
    cmp     word ptr [user_seg], 0
    je      short dos_done

    mov     byte ptr [in_callback], 1
    push    ax
    mov     ax, si
    xor     bh, bh
    mov     bl, byte ptr [cur_buttons]
    mov     cx, word ptr [cur_x]
    mov     dx, word ptr [cur_y]
    mov     si, word ptr [mickey_dx]
    mov     di, word ptr [mickey_dy]
    call    dword ptr [user_off]
    pop     ax
    mov     byte ptr [in_callback], 0

dos_done:
    ret
process_vmm_update ENDP

; -----------------------------------------------------------------------------
; IRQ 12 (INT 74h) ISR
; -----------------------------------------------------------------------------
irq12_isr PROC FAR
IFDEF CPU_86
    push    ax
    push    bx
    push    cx
    push    dx
    push    si
    push    di
ELSE
    pusha
ENDIF
    push    ds
    push    es

    push    cs
    pop     ds

    mov     dx, VMM_STATUS
    in      al, dx
    test    al, 01h
    jz      short dos_eoi

    mov     al, 20h
    out     0A0h, al
    out     020h, al

    call    process_vmm_update
    jmp     short dos_exit

dos_eoi:
    mov     al, 20h
    out     0A0h, al
    out     020h, al

dos_exit:
    pop     es
    pop     ds
IFDEF CPU_86
    pop     di
    pop     si
    pop     dx
    pop     cx
    pop     bx
    pop     ax
ELSE
    popa
ENDIF
    iret
irq12_isr ENDP

IFDEF CPU_86
; -----------------------------------------------------------------------------
; XT fallback: INT 1Ch timer tick (18.2 Hz) when no IRQ 12 exists on XT
; -----------------------------------------------------------------------------
int1c_isr PROC FAR
    push    ax
    push    dx
    mov     dx, VMM_STATUS
    in      al, dx
    test    al, 02h                 ; Updated bit set?
    jnz     short xt_dirty
    pop     dx
    pop     ax
    jmp     dword ptr cs:[old_int1c_off]

xt_dirty:
    push    bx
    push    cx
    push    si
    push    di
    push    ds
    push    es

    push    cs
    pop     ds
    call    process_vmm_update

    pop     es
    pop     ds
    pop     di
    pop     si
    pop     cx
    pop     bx
    pop     dx
    pop     ax
    jmp     dword ptr cs:[old_int1c_off]
int1c_isr ENDP
ENDIF

resident_end LABEL BYTE

; -----------------------------------------------------------------------------
; Non-resident installer
; -----------------------------------------------------------------------------
msg_not_found   db 'WpfApp4 Virtual Mouse (310h) not found.', 13, 10, '$'
msg_already     db 'WpfApp4 Virtual Mouse DOS driver already installed.', 13, 10, '$'
IFDEF CPU_386
msg_installed   db 'WpfApp4 Virtual Mouse DOS [386] installed (INT 33h, IRQ 12).', 13, 10, '$'
ELSE
IFDEF CPU_286
msg_installed   db 'WpfApp4 Virtual Mouse DOS [286] installed (INT 33h, IRQ 12).', 13, 10, '$'
ELSE
msg_installed   db 'WpfApp4 Virtual Mouse DOS [8086] installed (INT 33h, IRQ 12/Timer).', 13, 10, '$'
ENDIF
ENDIF

install:
    mov     dx, VMM_SIG0
    in      al, dx
    cmp     al, 'W'
    jne     inst_fail
    mov     dx, VMM_SIG1
    in      al, dx
    cmp     al, 'M'
    jne     inst_fail

    mov     ax, 3533h
    int     21h
    cmp     bx, 102h
    jb      short inst_do
    cmp     word ptr es:[bx-2], 4D57h
    jne     short inst_do

    xor     ax, ax
    int     33h
    mov     dx, offset msg_already
    mov     ah, 09h
    int     21h
    mov     ax, 4C00h
    int     21h

inst_do:
    mov     word ptr [old_int33_off], bx
    mov     word ptr [old_int33_seg], es

    mov     ax, 3574h
    int     21h
    mov     word ptr [old_int74_off], bx
    mov     word ptr [old_int74_seg], es

IFDEF CPU_86
    mov     ax, 351Ch
    int     21h
    mov     word ptr [old_int1c_off], bx
    mov     word ptr [old_int1c_seg], es

    mov     dx, offset int1c_isr
    mov     ax, 251Ch
    int     21h
ENDIF

    mov     dx, offset irq12_isr
    mov     ax, 2574h
    int     21h

    mov     dx, offset int33_handler
    mov     ax, 2533h
    int     21h

    in      al, 0A1h
    and     al, 0EFh
    out     0A1h, al
    in      al, 021h
    and     al, 0FBh
    out     021h, al

    mov     dx, VMM_STATUS
    mov     al, 1
    out     dx, al

    mov     dx, offset msg_installed
    mov     ah, 09h
    int     21h

    mov     dx, offset resident_end
    add     dx, 15
IFDEF CPU_86
    shr     dx, 1
    shr     dx, 1
    shr     dx, 1
    shr     dx, 1
ELSE
    shr     dx, 4
ENDIF
    mov     ax, 3100h
    int     21h

inst_fail:
    mov     dx, offset msg_not_found
    mov     ah, 09h
    int     21h
    mov     ax, 4C01h
    int     21h

END start
