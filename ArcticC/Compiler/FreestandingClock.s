.section .text
.code32

.set RTC_INDEX_PORT, 0x70
.set RTC_DATA_PORT, 0x71
.set RTC_SECONDS, 0x00
.set RTC_MINUTES, 0x02
.set RTC_HOURS, 0x04
.set RTC_DAY, 0x07
.set RTC_MONTH, 0x08
.set RTC_YEAR, 0x09
.set RTC_STATUS_A, 0x0a
.set RTC_STATUS_B, 0x0b
.set RTC_STATUS_D, 0x0d
.set RTC_CENTURY, 0x32
.set RTC_UPDATE_IN_PROGRESS, 0x80
.set RTC_CLOCK_STOPPED, 0x80
.set RTC_VALID_TIME, 0x80
.set RTC_BINARY_MODE, 0x04
.set RTC_24_HOUR_MODE, 0x02
.set RTC_PM_BIT, 0x80

.globl boot_rtc_read_time
.globl boot_rtc_read_datetime
.globl boot_calendar_month_info

# Language-level RTC readings use decimal YYYYMMDD and HHMMSS integers.
boot_system_local_date:
    call boot_rtc_read_datetime
    cmpl $-1, %edx
    je .Lsystem_clock_unavailable
    movl %edx, %eax
    shrl $24, %eax
    imull $1000000, %eax
    movl %edx, %ecx
    shrl $16, %ecx
    andl $255, %ecx
    imull $10000, %ecx
    addl %ecx, %eax
    movzbl %dh, %ecx
    imull $100, %ecx
    addl %ecx, %eax
    movzbl %dl, %ecx
    addl %ecx, %eax
    movl $BOOT_INT, %edx
    ret

boot_system_local_time:
    call boot_rtc_read_time
    cmpl $-1, %eax
    je .Lsystem_clock_unavailable
    movl %eax, %ecx
    shrl $16, %eax
    imull $10000, %eax
    movzbl %ch, %edx
    imull $100, %edx
    addl %edx, %eax
    movzbl %cl, %edx
    addl %edx, %eax
    movl $BOOT_INT, %edx
    ret

.Lsystem_clock_unavailable:
    xorl %eax, %eax
    movl $BOOT_NULL, %edx
    ret

# Return the guest local date/time as a DOS timestamp. Zero means that the
# RTC is unavailable or the year cannot be represented (1980 through 2107).
boot_rtc_read_dos_datetime:
    pushl %ebx
    call boot_rtc_read_datetime
    cmpl $-1, %edx
    je .Lrtc_dos_unavailable
    movl %eax, %ebx
    movl %edx, %eax
    shrl $24, %eax
    imull $100, %eax
    movl %edx, %ecx
    shrl $16, %ecx
    andl $255, %ecx
    leal -1980(%eax,%ecx), %eax
    cmpl $127, %eax
    ja .Lrtc_dos_unavailable
    shll $25, %eax
    movzbl %dh, %ecx
    shll $21, %ecx
    orl %ecx, %eax
    movzbl %dl, %ecx
    shll $16, %ecx
    orl %ecx, %eax
    movl %ebx, %edx
    shrl $16, %edx
    shll $11, %edx
    orl %edx, %eax
    movzbl %bh, %ecx
    shll $5, %ecx
    orl %ecx, %eax
    movzbl %bl, %ecx
    shrl $1, %ecx
    orl %ecx, %eax
    popl %ebx
    ret
.Lrtc_dos_unavailable:
    xorl %eax, %eax
    popl %ebx
    ret

# Return packed binary hours, minutes, seconds in EAX, or -1 if a stable
# reading is unavailable. The UI can retry without waiting for a rollover.
boot_rtc_read_time:
    xorl %eax, %eax
    jmp .Lrtc_read

# Also return packed binary century, year, month, day in EDX. An unsupported
# century or invalid calendar produces -1 in EDX while preserving valid time.
boot_rtc_read_datetime:
    movl $1, %eax
.Lrtc_read:
    pushl %ebp
    pushl %ebx
    pushl %esi
    pushl %edi
    movl %eax, %ebp
    call .Lrtc_sample
    cmpl $-1, %eax
    je .Lrtc_invalid
    movl %eax, %ebx
    movl %edx, %esi
    call .Lrtc_sample
    cmpl %ebx, %eax
    jne .Lrtc_invalid
    cmpl %esi, %edx
    jne .Lrtc_invalid

    movzbl %bl, %eax
    call .Lrtc_decode_component
    cmpl $59, %eax
    ja .Lrtc_invalid
    movl %eax, %ecx

    movzbl %bh, %eax
    call .Lrtc_decode_component
    cmpl $59, %eax
    ja .Lrtc_invalid
    shll $8, %eax
    orl %eax, %ecx

    movl %ebx, %eax
    shrl $16, %eax
    andl $0x7f, %eax
    call .Lrtc_decode_component
    testl $(RTC_24_HOUR_MODE << 24), %ebx
    jnz .Lrtc_check_24_hour
    cmpl $1, %eax
    jb .Lrtc_invalid
    cmpl $12, %eax
    ja .Lrtc_invalid
    jne .Lrtc_is_pm
    xorl %eax, %eax
.Lrtc_is_pm:
    testl $(RTC_PM_BIT << 16), %ebx
    jz .Lrtc_pack_result
    addl $12, %eax
    jmp .Lrtc_pack_result

.Lrtc_check_24_hour:
    testl $(RTC_PM_BIT << 16), %ebx
    jnz .Lrtc_invalid
    cmpl $23, %eax
    ja .Lrtc_invalid
.Lrtc_pack_result:
    shll $16, %eax
    orl %ecx, %eax
    testl %ebp, %ebp
    jz .Lrtc_return
    movl %eax, %edi
    call .Lrtc_decode_date
    movl %eax, %edx
    movl %edi, %eax
    jmp .Lrtc_return
.Lrtc_invalid:
    movl $-1, %eax
    movl %eax, %edx
.Lrtc_return:
    popl %edi
    popl %esi
    popl %ebx
    popl %ebp
    ret

# Append one raw RTC byte to a packed register, from high byte to low byte.
.macro rtc_append_byte index, target
    movb $\index, %al
    call .Lrtc_read_register
    shll $8, \target
    movzbl %al, %edx
    orl %edx, \target
.endm

# Capture mode, time, and optional calendar fields between update flag checks.
# The caller compares two snapshots to avoid combining fields across midnight.
.Lrtc_sample:
    movb $RTC_STATUS_D, %al
    call .Lrtc_read_register
    testb $RTC_VALID_TIME, %al
    jz .Lrtc_sample_unavailable
    movb $RTC_STATUS_A, %al
    call .Lrtc_read_register
    testb $RTC_UPDATE_IN_PROGRESS, %al
    jnz .Lrtc_sample_unavailable

    movb $RTC_STATUS_B, %al
    call .Lrtc_read_register
    testb $RTC_CLOCK_STOPPED, %al
    jnz .Lrtc_sample_unavailable
    movzbl %al, %ecx
    rtc_append_byte RTC_HOURS, %ecx
    rtc_append_byte RTC_MINUTES, %ecx
    rtc_append_byte RTC_SECONDS, %ecx

    xorl %edi, %edi
    testl %ebp, %ebp
    jz .Lrtc_sample_finish
    rtc_append_byte RTC_CENTURY, %edi
    rtc_append_byte RTC_YEAR, %edi
    rtc_append_byte RTC_MONTH, %edi
    rtc_append_byte RTC_DAY, %edi

.Lrtc_sample_finish:
    movb $RTC_STATUS_A, %al
    call .Lrtc_read_register
    testb $RTC_UPDATE_IN_PROGRESS, %al
    jnz .Lrtc_sample_unavailable
    movl %ecx, %eax
    movl %edi, %edx
    ret
.Lrtc_sample_unavailable:
    movl $-1, %eax
    ret

.Lrtc_decode_date:
    movl %esi, %eax
    andl $0xff, %eax
    call .Lrtc_decode_component
    cmpl $1, %eax
    jb .Lrtc_invalid_date
    cmpl $31, %eax
    ja .Lrtc_invalid_date
    movl %eax, %ecx

    movl %esi, %eax
    shrl $8, %eax
    andl $0xff, %eax
    call .Lrtc_decode_component
    cmpl $1, %eax
    jb .Lrtc_invalid_date
    cmpl $12, %eax
    ja .Lrtc_invalid_date
    shll $8, %eax
    orl %eax, %ecx

    movl %esi, %eax
    shrl $16, %eax
    andl $0xff, %eax
    call .Lrtc_decode_component
    cmpl $99, %eax
    ja .Lrtc_invalid_date
    shll $16, %eax
    orl %eax, %ecx

    movl %esi, %eax
    shrl $24, %eax
    call .Lrtc_decode_component
    # QEMU PC supplies the absolute century. A zero or invalid century
    # cannot identify the year reliably on a machine without that register.
    cmpl $1, %eax
    jb .Lrtc_invalid_date
    cmpl $99, %eax
    ja .Lrtc_invalid_date
    shll $24, %eax
    orl %eax, %ecx

    cmpb $2, %ch
    jne .Lrtc_check_day
    cmpb $29, %cl
    jne .Lrtc_check_day
    # A February 29 is valid in a leap year. Years divisible by 100
    # also need their century to be divisible by 4 (full year by 400).
    movl %ecx, %eax
    shrl $16, %eax
    testb $3, %al
    jnz .Lrtc_invalid_date
    testb %al, %al
    jnz .Lrtc_valid_date
    testb $3, %ah
    jnz .Lrtc_invalid_date
    jmp .Lrtc_valid_date

.Lrtc_check_day:
    movzbl %ch, %eax
    movzbl BOOT_LOAD_ADDRESS + (.Lrtc_month_days - multiboot_header) - 1(%eax), %edx
    cmpb %dl, %cl
    ja .Lrtc_invalid_date
.Lrtc_valid_date:
    movl %ecx, %eax
    ret
.Lrtc_invalid_date:
    movl $-1, %eax
    ret

# Convert AL from BCD if needed. Reject malformed digits before range checks.
.Lrtc_decode_component:
    testl $(RTC_BINARY_MODE << 24), %ebx
    jnz .Lrtc_decode_done
    movl %eax, %edx
    shrl $4, %edx
    andl $15, %eax
    cmpl $9, %eax
    ja .Lrtc_decode_invalid
    cmpl $9, %edx
    ja .Lrtc_decode_invalid
    leal (%edx,%edx,4), %edx
    leal (%eax,%edx,2), %eax
.Lrtc_decode_done:
    ret
.Lrtc_decode_invalid:
    movl $-1, %eax
    ret

# Only select indexes with bit 7 clear. Keep NMIs enabled and never write
# RTC data or read the interrupt acknowledgement register.
.Lrtc_read_register:
    outb %al, $RTC_INDEX_PORT
    inb $RTC_DATA_PORT, %al
    ret

# EAX is the Gregorian year and ECX is the month (1–12).
# Return the first weekday (Monday = 0) in EAX and the month length in EDX.
boot_calendar_month_info:
    cmpl $1, %eax
    jb .Lcalendar_invalid_month
    cmpl $9999, %eax
    ja .Lcalendar_invalid_month
    cmpl $1, %ecx
    jb .Lcalendar_invalid_month
    cmpl $12, %ecx
    ja .Lcalendar_invalid_month

    pushl %ebx
    pushl %esi
    pushl %edi
    movl %eax, %edi
    movl %ecx, %esi
    movzbl BOOT_LOAD_ADDRESS + (.Lrtc_month_days - multiboot_header) - 1(%esi), %ebx

    testl $3, %edi
    jnz .Lcalendar_common_year
    xorl %edx, %edx
    movl $100, %ecx
    divl %ecx
    testl %edx, %edx
    jnz .Lcalendar_leap_year
    testl $3, %eax
    jnz .Lcalendar_common_year
.Lcalendar_leap_year:
    cmpl $2, %esi
    ja .Lcalendar_use_leap_offset
    jb .Lcalendar_common_year
    incl %ebx
.Lcalendar_common_year:
    xorl %edx, %edx
    jmp .Lcalendar_start_weekday
.Lcalendar_use_leap_offset:
    movl $1, %edx
.Lcalendar_start_weekday:
    # 0001-01-01 was a Monday in the proleptic Gregorian calendar.
    # Count days before this month, including leap days in earlier years.
    decl %edi
    movzwl BOOT_LOAD_ADDRESS + (.Lcalendar_month_offsets - multiboot_header) - 2(,%esi,2), %esi
    addl %edx, %esi
    imull $365, %edi, %eax
    addl %eax, %esi
    movl %edi, %eax
    shrl $2, %eax
    addl %eax, %esi

    movl %edi, %eax
    xorl %edx, %edx
    movl $100, %ecx
    divl %ecx
    subl %eax, %esi
    shrl $2, %eax
    addl %esi, %eax
    xorl %edx, %edx
    movl $7, %ecx
    divl %ecx
    movl %edx, %eax
    movl %ebx, %edx
    popl %edi
    popl %esi
    popl %ebx
    ret
.Lcalendar_invalid_month:
    movl $-1, %eax
    xorl %edx, %edx
    ret

.Lrtc_month_days:
    .byte 31, 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31
.Lcalendar_month_offsets:
    .short 0, 31, 59, 90, 120, 151, 181, 212, 243, 273, 304, 334
