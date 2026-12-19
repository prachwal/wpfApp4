; Record sequential VRAM writes and reads across an address page boundary.
        ORG $1C01
        DW $1C0B, 10
        DB $9E, "7424", 0
        DW 0
        ORG $1D00
start:  PHP
        SEI
        LDA $D030
        PHA
        AND #$FE
        STA $D030
        LDX #18
        JSR readreg
        STA oldhi
        LDX #19
        JSR readreg
        STA oldlo
        JSR address
        LDY #0
        LDX #0
writeloop:
        STX index
writewait:
        BIT $D600
        BPL writewait
        LDX #31
        STX $D600
        LDX index
        LDA pattern,X
        STA $D601
        LDA $D600
        STA status
        LDX index
        LDA pattern,X
        JSR record
        INC index
        LDX index
        CPX #4
        BNE writeloop
        JSR address
        LDA #0
        STA index
readloop:
readwait:
        BIT $D600
        BPL readwait
        LDX #31
        STX $D600
        LDA $D601
        PHA
        LDA $D600
        STA status
        PLA
        JSR record
        INC index
        LDA index
        CMP #4
        BNE readloop
        LDX #18
        LDA oldhi
        JSR writereg
        LDX #19
        LDA oldlo
        JSR writereg
        PLA
        STA $D030
        PLP
        LDX #0
print:  LDA results,X
        PHA
        LSR A
        LSR A
        LSR A
        LSR A
        JSR hex
        PLA
        JSR hex
        INX
        TXA
        AND #3
        BNE next
        LDA #32
        JSR $FFD2
next:   CPX #32
        BNE print
        LDA #13
        JSR $FFD2
        RTS
hex:    AND #15
        CMP #10
        BCC digit
        CLC
        ADC #7
digit:  CLC
        ADC #48
        JMP $FFD2
address:
        LDX #18
        LDA #$2F
        JSR writereg
        LDX #19
        LDA #$FE
        JMP writereg
record: STA results,Y
        INY
        LDA status
        STA results,Y
        INY
        LDX #18
        JSR readreg
        STA results,Y
        INY
        LDX #19
        JSR readreg
        STA results,Y
        INY
        RTS
writereg:
        BIT $D600
        BPL writereg
        STX $D600
        STA $D601
        RTS
readreg:
        BIT $D600
        BPL readreg
        STX $D600
        LDA $D601
        RTS
oldhi:  DB 0
oldlo:  DB 0
index:  DB 0
status: DB 0
pattern: DB $12,$A5,$6C,$E3
results: DS 32
