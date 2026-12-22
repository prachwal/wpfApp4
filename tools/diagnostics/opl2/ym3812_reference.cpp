// Standalone trace adapter for an independently built BSD-licensed ymfm checkout.
#include "ymfm_opl.h"
#include <algorithm>
#include <cstdint>
#include <iostream>
#include <limits>
#include <string>

class clocked_interface final : public ymfm::ymfm_interface
{
public:
    void ymfm_set_timer(uint32_t timer, int32_t clocks) override
    {
        remaining[timer] = clocks < 0 ? infinity : clocks;
    }

    void advance(int64_t clocks)
    {
        while (clocks > 0)
        {
            auto step = std::min(clocks, std::min(remaining[0], remaining[1]));
            for (auto &timer : remaining) if (timer != infinity) timer -= step;
            clocks -= step;
            for (uint32_t i = 0; i < 2; ++i)
                if (remaining[i] == 0)
                {
                    remaining[i] = infinity;
                    m_engine->engine_timer_expired(i);
                }
        }
    }

private:
    static constexpr int64_t infinity = std::numeric_limits<int64_t>::max();
    int64_t remaining[2] = { infinity, infinity };
};

int main()
{
    clocked_interface clock;
    ymfm::ym3812 chip(clock);
    chip.reset();
    int64_t sample_phase = 0;
    char command;
    int a, b;
    while (std::cin >> command)
    {
        if (command == 'w' && std::cin >> a >> b) { chip.write_address(a); chip.write_data(b); }
        else if (command == 's' && std::cin >> a)
        {
            for (int i = 0; i < a; ++i)
            {
                ymfm::ym3812::output_data sample;
                chip.generate(&sample);
                std::cout << "s " << sample.data[0] << '\n';
            }
        }
        else if (command == 't' && std::cin >> a)
        {
            while (a > 0)
            {
                int step = std::min<int64_t>(a, 72 - sample_phase);
                clock.advance(step);
                sample_phase += step;
                a -= step;
                if (sample_phase == 72)
                {
                    ymfm::ym3812::output_data sample;
                    chip.generate(&sample);
                    sample_phase = 0;
                }
            }
        }
        else if (command == 'r') std::cout << "r " << int(chip.read_status()) << '\n';
        else return 1;
    }
}
