; Próba dwóch C64 z oryginalnym stosem ip65. Tester wpisuje numer stacji (1/2) pod $C010.
.import ip65_init, ip65_process, ip65_ctr_arp, cfg_ip, cfg_mac
.import udp_callback, udp_add_listener, udp_send, udp_send_dest
.import udp_send_src_port, udp_send_dest_port, udp_send_len, udp_inp
.exportzp ptr1, ptr2, ptr3, ptr4
.zeropage
ptr1: .res 2
ptr2: .res 2
ptr3: .res 2
ptr4: .res 2

.segment "STARTUP"
    sei
    cld
    ldx #$ff
    txs
    lda #7
    sta $00
    sta $01
    lda $c010
    sta cfg_ip+3
    lda #0
    jsr ip65_init
    bcs failure
    lda #<on_packet
    sta udp_callback
    lda #>on_packet
    sta udp_callback+1
    lda #$64
    ldx #0
    jsr udp_add_listener
    bcs failure
    ldx #3
copy_ip:
    lda cfg_ip,x
    sta udp_send_dest,x
    dex
    bpl copy_ip
    lda $c010
    eor #3
    sta udp_send_dest+3
    lda #$64
    sta udp_send_src_port
    sta udp_send_dest_port
    lda #4
    sta udp_send_len
    lda #1
    sta $c001
    cmp $c010
    beq send
receive:
    jsr ip65_process
    lda $c002
    beq receive
    lda $c010
    cmp #1
    beq done
send:
    lda $c010
    sta payload+3
    lda #<payload
    ldx #>payload
    jsr udp_send
    bcc sent
wait_arp:
    jsr ip65_process
    lda ip65_ctr_arp
    beq wait_arp
    jmp send
sent:
    lda $c010
    cmp #1
    beq receive
done:
    lda #$a5
    sta $c003
stop:
    jmp stop
failure:
    lda #$ff
    sta $c003
    jmp stop
on_packet:
    ldx #3
copy_payload:
    lda udp_inp+8,x
    sta $c100,x
    dex
    bpl copy_payload
    inc $c002
    rts
.data
payload: .byte $52,$00,$ff,0
