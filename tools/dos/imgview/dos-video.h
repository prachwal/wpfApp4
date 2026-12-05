#ifndef IMGVIEW_DOS_VIDEO_H
#define IMGVIEW_DOS_VIDEO_H

#define MAX_WIDTH 4096
typedef unsigned char Byte;

typedef struct {
    unsigned id, width, height, bits;
    const char *adapter;
    unsigned kind, pitch, segment, window, granularity, window_size;
    Byte shift[3], size[3];
} VideoMode;

extern VideoMode modes[];
unsigned detect_modes(void);
int set_mode(const VideoMode *mode);
void restore_mode(void);
unsigned long pixel_color(const VideoMode *mode, const Byte *rgba);
int write_rows(const VideoMode *mode, unsigned first, unsigned end, unsigned left, unsigned width,
    const unsigned long *pixels, const Byte *valid);

#endif
