#include "fractal.h"

#ifdef FRACTAL_FIXED
typedef int coordinate_t;
typedef long magnitude_t;
#define VALUE(n) ((coordinate_t)((n) * 4096))
#define PRODUCT(a, b) (((long)(a) * (b)) >> 12)
#define OFFSET(span, point, intervals) ((long)(span) * (point) / (intervals))
#else
typedef double coordinate_t;
typedef double magnitude_t;
#define VALUE(n) (n)
#define PRODUCT(a, b) ((a) * (b))
#define OFFSET(span, point, intervals) ((span) * (point) / (intervals))
#endif

void RENDER(fractal_t kind, unsigned char *pixels)
{
    coordinate_t left = kind == JULIA ? VALUE(-1.7) : VALUE(-2.2);
    coordinate_t top = kind == BURNING_SHIP ? VALUE(-1.1) : VALUE(1.1);
    coordinate_t height = kind == BURNING_SHIP ? VALUE(2.2) : VALUE(-2.2);
    coordinate_t columns[FRACTAL_WIDTH];
    int row, column;

    for (column = 0; column < FRACTAL_WIDTH; column++)
        columns[column] = left + OFFSET(VALUE(3.4), column, FRACTAL_WIDTH - 1);
    for (row = 0; row < FRACTAL_HEIGHT; row++) {
        coordinate_t py = top + OFFSET(height, row, FRACTAL_HEIGHT - 1);
        for (column = 0; column < FRACTAL_WIDTH; column++) {
            coordinate_t px = columns[column];
            coordinate_t cx = kind == JULIA ? VALUE(-0.8) : px;
            coordinate_t cy = kind == JULIA ? VALUE(0.156) : py;
            coordinate_t x = kind == JULIA ? px : 0;
            coordinate_t y = kind == JULIA ? py : 0;
            unsigned n;
            for (n = 0; n < FRACTAL_ITERATIONS; n++) {
                magnitude_t xx = PRODUCT(x, x), yy = PRODUCT(y, y);
                if (xx + yy > VALUE(4.0)) break;
                if (kind == BURNING_SHIP) {
                    if (x < 0) x = -x;
                    if (y < 0) y = -y;
                }
                y = 2 * PRODUCT(x, y) + cy;
                x = xx - yy + cx;
            }
            *pixels++ = (unsigned char)n;
        }
    }
}
