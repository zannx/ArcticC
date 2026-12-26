#include <stdint.h>
#include <inttypes.h>
#include <stdio.h>

static int64_t bench(int task, int scale) {
    int64_t state = 17, total = 0;
    if (task == 1) {
        for (int i = 0; i < 500000 * scale; ++i)
            state = state * 48271 % 2147483647;
        return state;
    }
    if (task == 2) {
        for (int n = 2; n <= 20000 * scale; ++n) {
            int d = 2;
            while (d * d <= n && n % d != 0) ++d;
            if (d * d > n) ++total;
        }
        return total;
    }
    for (int i = 0; i < 400000 * scale; ++i) {
        state = (state * 251 + 11) % 65521;
        total += state < 15000 ? -state : state;
    }
    return total;
}
int main(void) {
    int task = getchar() - '0';
    int scale = getchar() - '0';
    printf("%" PRId64, bench(task, scale));
    return 0;
}
