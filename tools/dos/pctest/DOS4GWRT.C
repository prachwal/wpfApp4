#include <stdio.h>
#include <stdlib.h>

int main(void)
{
    unsigned long bytes = 4UL * 1024UL * 1024UL;
    unsigned long words = bytes / sizeof(unsigned long);
    volatile unsigned long *memory = (volatile unsigned long *)malloc(bytes);
    unsigned long i;

    if (memory == NULL) {
        puts("DOS4GW FAIL: allocation");
        return 1;
    }

    for (i = 0; i < words; i++) memory[i] = i ^ 0x38603860UL;
    for (i = 0; i < words; i++) {
        if (memory[i] != (i ^ 0x38603860UL)) {
            printf("DOS4GW FAIL: verify at %08lX\n", i * sizeof(unsigned long));
            free((void *)memory);
            return 1;
        }
    }

    printf("DOS4GW PASS: %lu bytes at %08lX\n", bytes, (unsigned long)memory);
    free((void *)memory);
    return 0;
}
