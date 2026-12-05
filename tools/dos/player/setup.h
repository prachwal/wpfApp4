#ifndef PLAYER_SETUP_H
#define PLAYER_SETUP_H

#define PLAYER_MODE_AUTO 0
#define PLAYER_MODE_ADLIB 1
#define PLAYER_MODE_SB 2

typedef struct player_config {
    unsigned mode;
    unsigned opl_port;
    unsigned sb_base;
    unsigned sb_irq;
    unsigned sb_dma;
} player_config_t;

void setup_defaults(player_config_t *cfg);
int setup_load(const char *path, player_config_t *cfg);
int setup_run(player_config_t *cfg, const char *path);
int setup_detect_opl(unsigned port);

#endif
