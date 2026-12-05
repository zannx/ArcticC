using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using ArcticC.Projects;

namespace ArcticC.Compiler;

internal sealed partial class FreestandingVisualLayout
{
    private sealed partial class AssemblyOutput
    {
        private const string ShortcutSettingsDirectory = "/sistem/nastavitve";

        private void EmitDesktopShortcutStorage()
        {
            if (desktopShortcutLayouts.Count == 0)
                return;

            DesktopShortcut[] shortcuts = desktopShortcutLayouts[0].Items.Select(item => item.Shortcut).ToArray();
            string[] paths = DesktopShortcutSettingsPaths(shortcuts);
            Line($$"""
                .section .text
                .code32
                .set SHORTCUT_STORAGE_COUNT, {{shortcuts.Length}}
                .set SHORTCUT_STORAGE_PATHS, {{Address("boot_desktop_shortcut_storage_paths")}}
                .set SHORTCUT_STORAGE_POSITIONS, {{Address("boot_desktop_shortcut_positions")}}
                .set SHORTCUT_STORAGE_RECORD, {{Address("boot_desktop_shortcut_storage_record")}}
                .set SHORTCUT_STORAGE_HEX, {{Address("boot_desktop_shortcut_storage_hex")}}
                .set SHORTCUT_STORAGE_BYTES, 20
                .set SHORTCUT_STORAGE_VERSION, 0x31304353 # "SC01"

                # Restore only known shortcuts with valid versioned positions.
                # Leave RAM defaults or positions already assigned by startup.
                boot_desktop_shortcut_positions_load:
                    pushl %ebx
                    pushl %esi
                    pushl %edi
                    xorl %edi, %edi
                    call boot_fs_available
                    testl %eax, %eax
                    jz .Lshortcut_storage_load_done
                    movl $1, %ebx
                .Lshortcut_storage_load_next:
                    cmpl $0, SHORTCUT_STORAGE_POSITIONS(,%ebx,8)
                    js .Lshortcut_storage_load_path
                    cmpl $0, SHORTCUT_STORAGE_POSITIONS + 4(,%ebx,8)
                    jns .Lshortcut_storage_load_advance
                .Lshortcut_storage_load_path:
                    movl SHORTCUT_STORAGE_PATHS(,%ebx,4), %eax
                    call .Lshortcut_storage_find
                    testl %eax, %eax
                    jz .Lshortcut_storage_load_advance
                    cmpb $FS_FILE, FS_RECORD_TYPE(%eax)
                    jne .Lshortcut_storage_load_advance
                    pushl SHORTCUT_STORAGE_PATHS(,%ebx,4)
                    pushl $BOOT_TEXT
                    call boot_fs_read_text
                    addl $8, %esp
                    cmpl $BOOT_TEXT, %edx
                    jne .Lshortcut_storage_load_advance
                    cmpl $SHORTCUT_STORAGE_BYTES, (%eax)
                    jne .Lshortcut_storage_load_advance
                    cmpl $SHORTCUT_STORAGE_VERSION, 4(%eax)
                    jne .Lshortcut_storage_load_advance
                    leal 8(%eax), %esi
                    call .Lshortcut_storage_parse_hex
                    jc .Lshortcut_storage_load_advance
                    cmpl $GUI_LOGICAL_MAX_WIDTH, %eax
                    jae .Lshortcut_storage_load_advance
                    pushl %eax
                    call .Lshortcut_storage_parse_hex
                    popl %edx
                    jc .Lshortcut_storage_load_advance
                    cmpl $GUI_LOGICAL_MAX_HEIGHT, %eax
                    jae .Lshortcut_storage_load_advance
                    movl %edx, SHORTCUT_STORAGE_POSITIONS(,%ebx,8)
                    movl %eax, SHORTCUT_STORAGE_POSITIONS + 4(,%ebx,8)
                    incl %edi
                .Lshortcut_storage_load_advance:
                    incl %ebx
                    cmpl $SHORTCUT_STORAGE_COUNT, %ebx
                    jbe .Lshortcut_storage_load_next
                .Lshortcut_storage_load_done:
                    testl %edi, %edi
                    jz .Lshortcut_storage_load_return
                    movl ${{Address("boot_desktop_shortcut_storage_loaded_message")}}, %esi
                    movl $(.Lshortcut_storage_loaded_end - boot_desktop_shortcut_storage_loaded_message), %ecx
                    call boot_write_bytes
                    movl %edi, %eax
                    call boot_write_int
                    movb $10, %al
                    call boot_write_byte
                .Lshortcut_storage_load_return:
                    movl %edi, %eax
                    popl %edi
                    popl %esi
                    popl %ebx
                    ret

                # EAX is the changed shortcut ID. Update that one file only.
                boot_desktop_shortcut_positions_save:
                    pushl %ebx
                    pushl %esi
                    pushl %edi
                    movl %eax, %ebx
                    decl %eax
                    cmpl $SHORTCUT_STORAGE_COUNT, %eax
                    jae .Lshortcut_storage_save_failed
                    movl SHORTCUT_STORAGE_POSITIONS(,%ebx,8), %eax
                    cmpl $GUI_LOGICAL_MAX_WIDTH, %eax
                    jae .Lshortcut_storage_save_failed
                    movl SHORTCUT_STORAGE_POSITIONS + 4(,%ebx,8), %edx
                    cmpl $GUI_LOGICAL_MAX_HEIGHT, %edx
                    jae .Lshortcut_storage_save_failed
                    movl $(SHORTCUT_STORAGE_RECORD + 8), %edi
                    pushl %edx
                    call .Lshortcut_storage_format_hex
                    popl %eax
                    call .Lshortcut_storage_format_hex

                    call boot_fs_available
                    testl %eax, %eax
                    jz .Lshortcut_storage_save_failed
                    movl SHORTCUT_STORAGE_PATHS(,%ebx,4), %eax
                    call .Lshortcut_storage_find
                    testl %eax, %eax
                    jz .Lshortcut_storage_save_parents
                    # The ordinary file API follows links. The preference
                    # name must never redirect into another guest file.
                    cmpb $FS_FILE, FS_RECORD_TYPE(%eax)
                    jne .Lshortcut_storage_save_failed
                    jmp .Lshortcut_storage_save_write
                .Lshortcut_storage_save_parents:
                    movl ${{Address("boot_desktop_shortcut_storage_system")}}, %eax
                    call .Lshortcut_storage_ensure_directory
                    testl %eax, %eax
                    jz .Lshortcut_storage_save_failed
                    movl ${{Address("boot_desktop_shortcut_storage_directory")}}, %eax
                    call .Lshortcut_storage_ensure_directory
                    testl %eax, %eax
                    jz .Lshortcut_storage_save_failed
                .Lshortcut_storage_save_write:
                    pushl $SHORTCUT_STORAGE_RECORD
                    pushl $BOOT_TEXT
                    pushl SHORTCUT_STORAGE_PATHS(,%ebx,4)
                    pushl $BOOT_TEXT
                    call boot_fs_write_text
                    addl $16, %esp
                    testl %eax, %eax
                    jz .Lshortcut_storage_save_failed

                    movl ${{Address("boot_desktop_shortcut_storage_saved_message")}}, %esi
                    movl $(.Lshortcut_storage_saved_end - boot_desktop_shortcut_storage_saved_message), %ecx
                    call boot_write_bytes
                    movl %ebx, %eax
                    call boot_write_int
                    movb $10, %al
                    call boot_write_byte
                    movl $1, %eax
                    jmp .Lshortcut_storage_save_return
                .Lshortcut_storage_save_failed:
                    xorl %eax, %eax
                .Lshortcut_storage_save_return:
                    popl %edi
                    popl %esi
                    popl %ebx
                    ret

                # Inspect a canonical path directly in the validated catalog.
                # Unlike public file similarly named checks, this sees links.
                .Lshortcut_storage_find:
                    movl (%eax), %ecx
                    leal 4(%eax), %esi
                    jmp .Lfs_find

                .Lshortcut_storage_ensure_directory:
                    pushl %eax
                    call .Lshortcut_storage_find
                    testl %eax, %eax
                    jz .Lshortcut_storage_make_directory
                    popl %edx
                    cmpb $FS_DIRECTORY, FS_RECORD_TYPE(%eax)
                    sete %al
                    movzbl %al, %eax
                    ret
                .Lshortcut_storage_make_directory:
                    pushl $BOOT_TEXT
                    call boot_fs_create_directory
                    addl $8, %esp
                    ret

                # Parse exactly eight canonical lowercase ASCII hex digits.
                # ESI advances over the coordinate. Carry indicates error.
                .Lshortcut_storage_parse_hex:
                    movl $8, %ecx
                    xorl %eax, %eax
                .Lshortcut_storage_parse_digit:
                    movzbl (%esi), %edx
                    incl %esi
                    subl $'0', %edx
                    cmpl $9, %edx
                    jbe .Lshortcut_storage_parse_nibble
                    subl $('a' - '0'), %edx
                    cmpl $5, %edx
                    ja .Lshortcut_storage_parse_invalid
                    addl $10, %edx
                .Lshortcut_storage_parse_nibble:
                    shll $4, %eax
                    orl %edx, %eax
                    decl %ecx
                    jnz .Lshortcut_storage_parse_digit
                    clc
                    ret
                .Lshortcut_storage_parse_invalid:
                    stc
                    ret

                .Lshortcut_storage_format_hex:
                    movl $8, %ecx
                .Lshortcut_storage_format_digit:
                    roll $4, %eax
                    movl %eax, %edx
                    andl $15, %edx
                    movb SHORTCUT_STORAGE_HEX(%edx), %dl
                    movb %dl, (%edi)
                    incl %edi
                    decl %ecx
                    jnz .Lshortcut_storage_format_digit
                    ret

                .balign 4
                boot_desktop_shortcut_storage_record:
                    .long SHORTCUT_STORAGE_BYTES
                    .long SHORTCUT_STORAGE_VERSION
                    .space 16
                boot_desktop_shortcut_storage_hex:
                    .ascii "0123456789abcdef"
                boot_desktop_shortcut_storage_loaded_message:
                    .ascii "GUI shortcut positions loaded: "
                .Lshortcut_storage_loaded_end:
                boot_desktop_shortcut_storage_saved_message:
                    .ascii "GUI shortcut position saved: "
                .Lshortcut_storage_saved_end:
                .balign 4
                boot_desktop_shortcut_storage_paths:
                    .long 0
                """);
            foreach (DesktopShortcut shortcut in shortcuts)
                Format($"    .long {Address($"boot_desktop_shortcut_storage_path_{shortcut.Id}")}");

            EmitShortcutStoragePath("boot_desktop_shortcut_storage_system", "/sistem");
            EmitShortcutStoragePath("boot_desktop_shortcut_storage_directory", ShortcutSettingsDirectory);
            foreach (DesktopShortcut shortcut in shortcuts)
                EmitShortcutStoragePath(FormattableString.Invariant($"boot_desktop_shortcut_storage_path_{shortcut.Id}"), paths[shortcut.Id]);
        }

        private static string[] DesktopShortcutSettingsPaths(IReadOnlyList<DesktopShortcut> shortcuts)
        {
            var paths = new string[shortcuts.Count + 1];
            var usedKeys = new HashSet<ulong>();
            foreach (IGrouping<string, DesktopShortcut> group in shortcuts.GroupBy(NormalizeRoute, StringComparer.Ordinal))
            {
                int occurrence = 0;
                foreach (DesktopShortcut shortcut in group.OrderBy(item => item.Launcher.Design?.Text ?? item.Caption, StringComparer.Ordinal))
                {
                    string identity = FormattableString.Invariant($"{group.Key}\0{occurrence++}");
                    ulong key = BinaryPrimitives.ReadUInt64LittleEndian(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
                    if (!usedKeys.Add(key))
                        throw new NativeCompilationException("Two desktop shortcuts have the same storage key.");
                    paths[shortcut.Id] = FormattableString.Invariant($"{ShortcutSettingsDirectory}/bliznjica-{key:x16}.txt");
                }
            }
            return paths;

            static string NormalizeRoute(DesktopShortcut shortcut)
            {
                string route = (shortcut.Application?.Screen.Route ?? shortcut.Launcher.OpenLayout ?? ProjectWorkspace.LayoutFileName)
                    .Replace('\\', '/').Normalize();
                return OperatingSystem.IsWindows() ? route.ToUpperInvariant() : route;
            }
        }

        private void EmitShortcutStoragePath(string label, string path)
        {
            Line(".balign 4");
            Format($"{label}:");
            Format($"    .long {Encoding.UTF8.GetByteCount(path)}");
            EmitText(label + "_bytes", path);
        }
    }
}
