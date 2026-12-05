@ECHO OFF
REM BENCH286: Dhrystone 2.1, 80286 code (DHRY2). Only for AT (286+); on an 8088 it stops with an invalid opcode.
C:
CD \BENCH
ECHO Dhrystone 2.1 (286 code) > RESULT286.TXT
DHRY2 >> RESULT286.TXT
ECHO BENCH286 DONE >> RESULT286.TXT
