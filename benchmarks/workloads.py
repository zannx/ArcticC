import sys


def bench(task, scale):
    state, total = 17, 0
    if task == 1:
        for _ in range(500000 * scale):
            state = state * 48271 % 2147483647
        return state
    if task == 2:
        for n in range(2, 20000 * scale + 1):
            d = 2
            while d * d <= n and n % d:
                d += 1
            if d * d > n:
                total += 1
        return total
    for _ in range(400000 * scale):
        state = (state * 251 + 11) % 65521
        total += -state if state < 15000 else state
    return total


if __name__ == "__main__":
    print(bench(*map(int, sys.stdin.read(2))), end="")
