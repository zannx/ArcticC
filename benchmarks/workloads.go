package main

import (
	"fmt"
	"io"
	"os"
)

func bench(task, scale int) int64 {
	var state, total int64 = 17, 0
	if task == 1 {
		for i := 0; i < 500000*scale; i++ {
			state = state * 48271 % 2147483647
		}
		return state
	}
	if task == 2 {
		for n := 2; n <= 20000*scale; n++ {
			d := 2
			for d*d <= n && n%d != 0 {
				d++
			}
			if d*d > n {
				total++
			}
		}
		return total
	}
	for i := 0; i < 400000*scale; i++ {
		state = (state*251 + 11) % 65521
		if state < 15000 {
			total -= state
		} else {
			total += state
		}
	}
	return total
}
func main() {
	var input [2]byte
	if _, err := io.ReadFull(os.Stdin, input[:]); err != nil {
		panic(err)
	}
	fmt.Print(bench(int(input[0]-'0'), int(input[1]-'0')))
}
