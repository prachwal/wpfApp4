#ifndef FRACTAL_H
#define FRACTAL_H

#define FRACTAL_WIDTH 58
#define FRACTAL_HEIGHT 19
#define FRACTAL_ITERATIONS 32

typedef enum { MANDELBROT, JULIA, BURNING_SHIP, FRACTAL_COUNT } fractal_t;

void render_soft(fractal_t kind, unsigned char *pixels);
void render_x87(fractal_t kind, unsigned char *pixels);

#endif
