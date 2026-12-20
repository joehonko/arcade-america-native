cd "$1" && for s in seg*.bin; do objdump -D -b binary -m i8086 -M intel --adjust-vma=0 "$s" > "${s%.bin}.asm"; done; wc -l *.asm | tail -1
