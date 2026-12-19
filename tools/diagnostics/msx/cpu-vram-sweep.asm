; MSX-DOS COM. The builder appends write routines, phase sled and records.
        ORG 0100H
        DI
        LD A,(0F3DFH)
        LD (old0),A
        LD A,(0F3E0H)
        LD (old1),A
        LD A,(0FFE7H)
        LD (old8),A
        LD A,(0FFEDH)
        LD (old14),A
        LD A,(0FFEEH)
        LD (old15),A
        LD B,14
        XOR A
        CALL write_reg
        LD B,15
        LD A,2
        CALL write_reg
        LD B,1
        LD A,40H
        CALL write_reg
        LD B,0
        LD A,6
        CALL write_reg
        CALL read_pair
        LD (saved_second),A
        LD A,D
        LD (saved_first),A
        ; SCREEN 7/8 interleave VRAM banks differently from SCREEN 5/6.
        LD B,0
        LD A,10
        CALL write_reg
        CALL read_pair
        LD (saved_banked_second),A
        LD A,D
        LD (saved_banked_first),A
        LD IX,records
next_record:
        LD A,(IX+0)
        OR A
        JP Z,restore
        LD A,(IX+1)
        LD B,0
        CALL write_reg
        LD A,(old8)
        AND 0FDH
        OR (IX+2)
        LD B,8
        CALL write_reg
        LD A,40H
        LD B,1
        CALL write_reg
        ; Clear the two test bytes with safe spacing.
        CALL write_address
        XOR A
        OUT (98H),A
        CALL settle
        XOR A
        OUT (98H),A
        CALL wait_frame
        LD A,(IX+4)
        CALL phase_delay
        CALL write_address
        LD E,(IX+3)
        LD D,0
        LD HL,write_table
        ADD HL,DE
        ADD HL,DE
        LD E,(HL)
        INC HL
        LD D,(HL)
        EX DE,HL
        LD A,0A5H
        CALL jump_hl
        CALL settle
        CALL read_pair
        LD (IX+5),D
        LD (IX+6),A
        LD DE,7
        ADD IX,DE
        JP next_record
restore:
        LD B,0
        LD A,6
        CALL write_reg
        CALL write_address
        LD A,(saved_first)
        OUT (98H),A
        CALL settle
        LD A,(saved_second)
        OUT (98H),A
        CALL settle
        LD B,0
        LD A,10
        CALL write_reg
        CALL write_address
        LD A,(saved_banked_first)
        OUT (98H),A
        CALL settle
        LD A,(saved_banked_second)
        OUT (98H),A
        CALL settle
        LD A,(old0)
        LD B,0
        CALL write_reg
        LD A,(old1)
        LD B,1
        CALL write_reg
        LD A,(old8)
        LD B,8
        CALL write_reg
        LD A,(old14)
        LD B,14
        CALL write_reg
        LD A,(old15)
        LD B,15
        CALL write_reg
        EI
        LD HL,heading
        CALL puts
        LD IX,records
print_record:
        LD A,(IX+0)
        OR A
        JP Z,0
        CALL putchar
        CALL comma
        LD A,(IX+2)
        ADD A,30H
        CALL putchar
        CALL comma
        LD A,(IX+3)
        ADD A,30H
        CALL putchar
        CALL comma
        LD A,(IX+4)
        ADD A,30H
        CALL putchar
        CALL comma
        LD A,(IX+5)
        CALL hexbyte
        CALL comma
        LD A,(IX+6)
        CALL hexbyte
        LD A,13
        CALL putchar
        LD A,10
        CALL putchar
        LD DE,7
        ADD IX,DE
        JR print_record
write_reg:
        OUT (99H),A
        LD A,B
        OR 80H
        OUT (99H),A
        CALL settle
        RET
write_address:
        XOR A
        OUT (99H),A
        LD A,70H
        OUT (99H),A
        RET
read_pair:
        XOR A
        OUT (99H),A
        LD A,30H
        OUT (99H),A
        CALL settle
        IN A,(98H)
        LD D,A
        CALL settle
        IN A,(98H)
        RET
wait_frame:
        IN A,(99H)
        AND 40H
        JR Z,wait_frame
wait_active:
        IN A,(99H)
        AND 40H
        JR NZ,wait_active
        RET
phase_delay:
        LD E,A
        ADD A,A
        ADD A,A
        ADD A,E
        LD E,A
        LD D,0
        LD HL,phase_end
        OR A
        SBC HL,DE
jump_hl:
        JP (HL)
settle:
        NOP
        NOP
        NOP
        NOP
        NOP
        RET
comma:
        LD A,44
        JP putchar
hexbyte:
        PUSH AF
        RRCA
        RRCA
        RRCA
        RRCA
        CALL nibble
        POP AF
nibble:
        AND 0FH
        ADD A,30H
        CP 3AH
        JR C,putchar
        ADD A,7
putchar:
        PUSH AF
        PUSH BC
        PUSH DE
        PUSH HL
        PUSH IX
        LD E,A
        LD C,2
        CALL 5
        POP IX
        POP HL
        POP DE
        POP BC
        POP AF
        RET
puts:
        LD A,(HL)
        OR A
        RET Z
        CALL putchar
        INC HL
        JR puts
heading:
        DB "screen,r8_mask,nops,phase,first,second",13,10,0
old0:   DB 0
old1:   DB 0
old8:   DB 0
old14:  DB 0
old15:  DB 0
saved_first:  DB 0
saved_second: DB 0
saved_banked_first: DB 0
saved_banked_second: DB 0
