"""Windows floating quick notes · standard-library-only Tkinter app.

Features: always-on-top toggle, fold-to-edge tab, multiple independent TXT files,
recent file switching, autosave, transparency, resizable window and persistent state.
"""
from __future__ import annotations

import json
import os
import re
import sys
import tempfile
import tkinter as tk
from datetime import datetime
from pathlib import Path
from tkinter import filedialog, messagebox

APP_DIR = Path(sys.executable if getattr(sys, "frozen", False) else __file__).resolve().parent
SETTINGS_FILE = APP_DIR / "settings.json"
LEGACY_FILE = APP_DIR / "随手记.txt"
DEFAULT_NOTES_DIR = APP_DIR / "笔记"
DEFAULT_FILE = DEFAULT_NOTES_DIR / "随手记.txt"

DEFAULT_WIDTH = 360
DEFAULT_HEIGHT = 245
MIN_WIDTH = 290
MIN_HEIGHT = 170
TAB_WIDTH = 118
TAB_HEIGHT = 38
AUTOSAVE_MS = 650
SETTINGS_SAVE_MS = 900
RECENT_LIMIT = 12

BG = "#F5F6F8"
BORDER = "#DAE2EC"
INK = "#203047"
MUTED = "#728098"


def atomic_write(path: Path, data: bytes) -> None:
    """Replace a file atomically, with the temp file on the same filesystem."""
    path.parent.mkdir(parents=True, exist_ok=True)
    temp_name = None
    try:
        fd, temp_name = tempfile.mkstemp(prefix=f".{path.stem}-", suffix=".tmp", dir=str(path.parent))
        with os.fdopen(fd, "wb") as out:
            out.write(data)
            out.flush()
            os.fsync(out.fileno())
        os.replace(temp_name, path)
    finally:
        if temp_name and os.path.exists(temp_name):
            try:
                os.unlink(temp_name)
            except OSError:
                pass


def read_note(path: Path) -> tuple[str, str, str]:
    """Return editable text, original encoding and newline style."""
    data = path.read_bytes()
    if data.startswith(b"\xef\xbb\xbf"):
        encoding = "utf-8-sig"
        decoded = data.decode(encoding)
    else:
        try:
            decoded = data.decode("utf-8")
            encoding = "utf-8"
        except UnicodeDecodeError:
            decoded = data.decode("gb18030")
            encoding = "gb18030"
    newline = "\r\n" if "\r\n" in decoded else ("\r" if "\r" in decoded else "\n")
    return decoded.replace("\r\n", "\n").replace("\r", "\n"), encoding, newline


class FloatingNotes:
    def __init__(self) -> None:
        self.root = tk.Tk()
        self.root.title("随手记 · 悬浮便签")
        self.root.configure(bg=BG)
        self.root.minsize(MIN_WIDTH, MIN_HEIGHT)

        self.settings = self._read_settings()
        self.on_top = tk.BooleanVar(value=bool(self.settings.get("always_on_top", True)))
        self.opacity = self._safe_opacity(self.settings.get("opacity", 1.0))

        self._save_job: str | None = None
        self._settings_job: str | None = None
        self._loading = False
        self._dirty = False
        self._folded = False
        self._last_save_error = ""

        self.current_file: Path | None = None
        self.current_encoding = "utf-8"
        self.current_newline = "\n"
        self.recent: list[Path] = self._load_recent()

        self._last_normal_geometry = self._restore_geometry()
        self.root.attributes("-topmost", self.on_top.get())
        self.root.attributes("-alpha", self.opacity)

        self._build_ui()
        self._build_edge_tab()
        self._load_initial_note()
        self._bind_keys()
        self.root.bind("<Configure>", self._on_configure)
        self.root.protocol("WM_DELETE_WINDOW", self._on_close)
        self.editor.focus_set()

    @staticmethod
    def _safe_opacity(raw: object) -> float:
        try:
            return max(0.70, min(1.0, float(raw)))
        except (ValueError, TypeError):
            return 1.0

    @staticmethod
    def _read_settings() -> dict:
        try:
            contents = json.loads(SETTINGS_FILE.read_text(encoding="utf-8"))
            return contents if isinstance(contents, dict) else {}
        except (OSError, ValueError, UnicodeError):
            return {}

    @staticmethod
    def _store_path(path: Path) -> str:
        # Relative paths keep the default notes portable when moving the folder.
        try:
            return str(path.resolve().relative_to(APP_DIR))
        except ValueError:
            return str(path.resolve())

    @staticmethod
    def _restore_path(raw: object) -> Path | None:
        if not isinstance(raw, str) or not raw.strip():
            return None
        path = Path(raw)
        return (path if path.is_absolute() else APP_DIR / path).resolve()

    def _load_recent(self) -> list[Path]:
        values = self.settings.get("recent_files", [])
        result: list[Path] = []
        if not isinstance(values, list):
            return result
        for value in values[:RECENT_LIMIT * 2]:
            p = self._restore_path(value)
            if p and p not in result:
                result.append(p)
        return result[:RECENT_LIMIT]

    def _restore_geometry(self) -> str:
        geometry = self.settings.get("geometry", "")
        if isinstance(geometry, str):
            match = re.fullmatch(r"(\d+)x(\d+)([+-]\d+)([+-]\d+)", geometry)
            if match:
                width, height, x, y = map(int, match.groups())
                sw, sh = self.root.winfo_screenwidth(), self.root.winfo_screenheight()
                if (MIN_WIDTH <= width <= sw and MIN_HEIGHT <= height <= sh and
                        -width + 80 <= x <= sw - 80 and 0 <= y <= sh - 60):
                    self.root.geometry(geometry)
                    return geometry
        x = max(0, self.root.winfo_screenwidth() - DEFAULT_WIDTH - 60)
        geometry = f"{DEFAULT_WIDTH}x{DEFAULT_HEIGHT}+{x}+110"
        self.root.geometry(geometry)
        return geometry

    def _button(self, parent: tk.Misc, text: str, command, *, bg: str = "#E8EDF4") -> tk.Button:
        return tk.Button(parent, text=text, command=command, bd=0, relief="flat",
                         font=("Microsoft YaHei UI", 9), padx=7, pady=4,
                         bg=bg, activebackground="#D5E2F0", fg=INK, cursor="hand2")

    def _build_ui(self) -> None:
        header = tk.Frame(self.root, bg=BG)
        header.pack(fill="x", padx=8, pady=(7, 4))

        line1 = tk.Frame(header, bg=BG)
        line1.pack(fill="x")
        self.pin_button = tk.Checkbutton(
            line1, variable=self.on_top, command=self._apply_topmost,
            indicatoron=False, bd=0, relief="flat", padx=8, pady=4,
            font=("Microsoft YaHei UI", 9), bg="#E8EDF4", fg=INK,
            activebackground="#D5E2F0", selectcolor="#D8E7FA", cursor="hand2")
        self.pin_button.pack(side="left")
        self._update_pin_text()
        self.fold_button = self._button(line1, "折叠 ▶", self._fold)
        self.fold_button.pack(side="right", padx=(3, 0))
        self.opacity_button = self._button(line1, "透明度 ▾", self._show_opacity, bg=BG)
        self.opacity_button.pack(side="right")

        line2 = tk.Frame(header, bg=BG)
        line2.pack(fill="x", pady=(6, 0))
        self._button(line2, "+ 新建", self._new_file).pack(side="left", padx=(0, 4))
        self._button(line2, "打开 TXT", self._open_file).pack(side="left", padx=(0, 5))
        self.file_menu = tk.Menu(self.root, tearoff=False)
        self.file_button = tk.Menubutton(
            line2, text="选择笔记 ▾", menu=self.file_menu, direction="below",
            bg="#E7EDF5", activebackground="#D8E5F4", fg=INK,
            bd=0, relief="flat", font=("Microsoft YaHei UI", 9), padx=6, pady=5,
            anchor="w", cursor="hand2")
        self.file_button.pack(side="left", fill="x", expand=True)

        content = tk.Frame(self.root, bg="#FFFFFF", highlightthickness=1,
                           highlightbackground=BORDER)
        content.pack(fill="both", expand=True, padx=8)
        bar = tk.Scrollbar(content, width=9)
        bar.pack(side="right", fill="y")
        self.editor = tk.Text(
            content, wrap="word", undo=True, maxundo=1000,
            font=("Microsoft YaHei UI", 10), bg="#FFFFFF", fg="#1D2939",
            insertbackground="#1D2939", selectbackground="#C4DAF7",
            bd=0, relief="flat", padx=9, pady=8, spacing1=1, spacing3=1,
            yscrollcommand=bar.set)
        self.editor.pack(side="left", fill="both", expand=True)
        bar.configure(command=self.editor.yview)
        self.editor.bind("<<Modified>>", self._on_text_modified)

        footer = tk.Frame(self.root, bg=BG)
        footer.pack(fill="x", padx=10, pady=(3, 5))
        tk.Label(footer, text="可拖动边框调整大小", bg=BG, fg=MUTED,
                 font=("Microsoft YaHei UI", 8)).pack(side="left")
        self.status = tk.Label(footer, text="", bg=BG, fg=MUTED,
                               font=("Microsoft YaHei UI", 8), anchor="e")
        self.status.pack(side="right")

        self.opacity_menu = tk.Menu(self.root, tearoff=False)
        for percent in (100, 95, 90, 80, 70):
            self.opacity_menu.add_command(
                label=f"{percent}%", command=lambda x=percent: self._set_opacity(x / 100))
        self.context_menu = tk.Menu(self.root, tearoff=False)
        for label, event_name in (("剪切", "<<Cut>>"), ("复制", "<<Copy>>"), ("粘贴", "<<Paste>>")):
            self.context_menu.add_command(label=label, command=lambda e=event_name: self.editor.event_generate(e))
        self.context_menu.add_separator()
        self.context_menu.add_command(label="全选", command=lambda: self.editor.tag_add("sel", "1.0", "end-1c"))
        self.editor.bind("<Button-3>", self._show_context_menu)

    def _build_edge_tab(self) -> None:
        self.tab = tk.Toplevel(self.root)
        self.tab.withdraw()
        self.tab.overrideredirect(True)
        self.tab.configure(bg="#2E507A")
        # Keep the collapsed tab accessible even when the editor itself is not pinned.
        self.tab.attributes("-topmost", True)
        self.tab.attributes("-alpha", self.opacity)
        self.tab.geometry(f"{TAB_WIDTH}x{TAB_HEIGHT}+0+0")
        main = tk.Button(self.tab, text="便签 ◀ 展开", command=self._expand,
                         font=("Microsoft YaHei UI", 9), fg="white", bg="#2E507A",
                         activebackground="#3D638E", activeforeground="white",
                         bd=0, relief="flat", cursor="hand2")
        main.pack(side="left", fill="both", expand=True)
        close = tk.Button(self.tab, text="×", command=self._on_close,
                          font=("Microsoft YaHei UI", 12), fg="white", bg="#2E507A",
                          activebackground="#A73838", activeforeground="white",
                          bd=0, relief="flat", width=2, cursor="hand2")
        close.pack(side="right", fill="y")
        menu = tk.Menu(self.tab, tearoff=False)
        menu.add_command(label="展开便签", command=self._expand)
        menu.add_command(label="退出", command=self._on_close)
        self.tab.bind("<Button-3>", lambda e: self._popup(menu, e.x_root, e.y_root))
        main.bind("<Button-3>", lambda e: self._popup(menu, e.x_root, e.y_root))
        self.tab.protocol("WM_DELETE_WINDOW", self._on_close)

    @staticmethod
    def _popup(menu: tk.Menu, x: int, y: int) -> None:
        try:
            menu.tk_popup(x, y)
        finally:
            menu.grab_release()

    def _show_context_menu(self, event: tk.Event) -> None:
        self._popup(self.context_menu, event.x_root, event.y_root)

    def _show_opacity(self) -> None:
        self._popup(self.opacity_menu, self.opacity_button.winfo_rootx(),
                    self.opacity_button.winfo_rooty() + self.opacity_button.winfo_height())

    def _set_opacity(self, opacity: float) -> None:
        self.opacity = opacity
        self.root.attributes("-alpha", opacity)
        self.tab.attributes("-alpha", opacity)
        self._schedule_settings_save()

    def _update_pin_text(self) -> None:
        self.pin_button.configure(text="● 始终置顶" if self.on_top.get() else "○ 不置顶")

    def _apply_topmost(self) -> None:
        self.root.attributes("-topmost", self.on_top.get())
        self._update_pin_text()
        self._schedule_settings_save()

    def _load_initial_note(self) -> None:
        saved = self._restore_path(self.settings.get("current_file"))
        candidates = [saved, LEGACY_FILE, *self.recent, DEFAULT_FILE]
        for candidate in candidates:
            if candidate is None:
                continue
            try:
                if not candidate.exists():
                    if candidate != DEFAULT_FILE:
                        continue
                    DEFAULT_NOTES_DIR.mkdir(parents=True, exist_ok=True)
                    candidate.touch(exist_ok=True)
                self._activate_file(candidate)
                return
            except (OSError, UnicodeError) as exc:
                messagebox.showerror("读取笔记失败", f"无法读取：\n{candidate}\n\n{exc}")
        self.status.configure(text="请选择新建或打开", fg="#A33B31")
        self._update_file_menu()

    def _activate_file(self, path: Path, prepared: tuple[str, str, str] | None = None) -> None:
        text, encoding, newline = prepared if prepared is not None else read_note(path)
        self._loading = True
        try:
            self.editor.delete("1.0", "end")
            self.editor.insert("1.0", text)
            self.editor.edit_reset()
            self.editor.edit_modified(False)
        finally:
            self._loading = False
        self.current_file = path.resolve()
        self.current_encoding = encoding
        self.current_newline = newline
        self._dirty = False
        self._last_save_error = ""
        self._remember(path)
        self.status.configure(text="已打开", fg=MUTED)
        self.root.title(f"{path.name} - 随手记")
        self._update_file_menu()
        self._schedule_settings_save()

    def _remember(self, path: Path) -> None:
        path = path.resolve()
        self.recent = [path, *(p for p in self.recent if p != path)][:RECENT_LIMIT]

    def _update_file_menu(self) -> None:
        if self.current_file:
            name = self.current_file.name
            # Keep file name visible in narrow windows.
            if len(name) > 17:
                name = name[:12] + "…" + name[-4:]
            mark = "*" if self._dirty else ""
            self.file_button.configure(text=f"{mark}{name} ▾")
        else:
            self.file_button.configure(text="选择笔记 ▾")
        self.file_menu.delete(0, "end")
        self.file_menu.add_command(label="另存为…  Ctrl+Shift+S", command=self._save_as)
        self.file_menu.add_separator()
        if not self.recent:
            self.file_menu.add_command(label="暂无最近文件", state="disabled")
        else:
            for path in self.recent:
                selected = "✓ " if self.current_file == path else "    "
                # Show full path in menus: same-named notes stay distinguishable.
                self.file_menu.add_command(
                    label=f"{selected}{path}",
                    command=lambda p=path: self._switch_to(p))

    def _switch_to(self, path: Path) -> bool:
        path = path.resolve()
        if self.current_file == path:
            return True
        if not self._ensure_saved():
            return False
        try:
            prepared = read_note(path)  # Read before changing current file.
        except (OSError, UnicodeError) as exc:
            messagebox.showerror("打开失败", f"无法读取 TXT 文件：\n{path}\n\n{exc}")
            return False
        self._activate_file(path, prepared)
        self.editor.focus_set()
        return True

    def _new_file(self) -> None:
        if not self._ensure_saved():
            return
        path_str = filedialog.asksaveasfilename(
            parent=self.root, title="新建独立 TXT 笔记", defaultextension=".txt",
            initialdir=str(DEFAULT_NOTES_DIR if DEFAULT_NOTES_DIR.exists() else APP_DIR),
            initialfile="新笔记.txt", filetypes=[("TXT 文本文件", "*.txt")])
        if not path_str:
            return
        path = Path(path_str).resolve()
        try:
            # Never silently erase an existing file during 'New'.
            with path.open("xb"):
                pass
        except FileExistsError:
            messagebox.showwarning("文件已存在", "这个文件已经存在。请使用“打开 TXT”来编辑它，不会覆盖原文件。")
            return
        except OSError as exc:
            messagebox.showerror("新建失败", f"无法创建：\n{path}\n\n{exc}")
            return
        self._activate_file(path, ("", "utf-8", "\n"))
        self.editor.focus_set()

    def _open_file(self) -> None:
        if not self._ensure_saved():
            return
        initial_dir = str(self.current_file.parent if self.current_file else DEFAULT_NOTES_DIR)
        path_str = filedialog.askopenfilename(
            parent=self.root, title="打开 TXT 笔记", initialdir=initial_dir,
            filetypes=[("TXT 文本文件", "*.txt"), ("所有文件", "*.*")])
        if path_str:
            self._switch_to(Path(path_str))

    def _save_as(self) -> None:
        if not self.current_file:
            self._new_file()
            return
        if not self._ensure_saved():
            return
        path_str = filedialog.asksaveasfilename(
            parent=self.root, title="将当前笔记另存为 TXT", defaultextension=".txt",
            initialdir=str(self.current_file.parent), initialfile=self.current_file.name,
            filetypes=[("TXT 文本文件", "*.txt")])
        if not path_str:
            return
        path = Path(path_str).resolve()
        if path == self.current_file:
            return
        if path.exists() and not messagebox.askyesno(
                "确认覆盖", f"文件已经存在，是否用当前笔记覆盖它？\n\n{path}"):
            return
        try:
            contents = self.editor.get("1.0", "end-1c")
            atomic_write(path, contents.encode("utf-8"))
        except (OSError, UnicodeError) as exc:
            messagebox.showerror("另存失败", f"没有覆盖当前笔记：\n{exc}")
            return
        self._activate_file(path, (contents, "utf-8", "\n"))
        self.status.configure(text="已另存", fg=MUTED)

    def _on_text_modified(self, _event: tk.Event) -> None:
        if not self.editor.edit_modified():
            return
        self.editor.edit_modified(False)
        if self._loading:
            return
        self._dirty = True
        self.status.configure(text="待自动保存…", fg="#94652C")
        self._update_file_menu()
        if self._save_job is not None:
            self.root.after_cancel(self._save_job)
        self._save_job = self.root.after(AUTOSAVE_MS, self._save_current)

    def _save_current(self) -> bool:
        self._save_job = None
        if not self._dirty:
            return True
        if self.current_file is None:
            self.status.configure(text="请先新建 TXT", fg="#A33B31")
            return False
        try:
            contents = self.editor.get("1.0", "end-1c")
            data = contents.replace("\n", self.current_newline).encode(self.current_encoding)
            atomic_write(self.current_file, data)
        except (OSError, UnicodeError) as exc:
            self.status.configure(text="保存失败！", fg="#B42318")
            error = str(exc)
            # Only show one popup per distinct failure, rather than on every keypress.
            if self._last_save_error != error:
                self._last_save_error = error
                messagebox.showerror("保存失败", f"笔记内容仍在编辑框内，没有丢失。\n\n{self.current_file}\n\n{exc}")
            return False
        self._last_save_error = ""
        self._dirty = False
        self.status.configure(text=datetime.now().strftime("已保存 %H:%M"), fg=MUTED)
        self._update_file_menu()
        return True

    def _ensure_saved(self) -> bool:
        if self._save_job is not None:
            self.root.after_cancel(self._save_job)
            self._save_job = None
        return self._save_current() if self._dirty else True

    def _bind_keys(self) -> None:
        self.root.bind("<Control-n>", lambda e: self._shortcut(self._new_file))
        self.root.bind("<Control-o>", lambda e: self._shortcut(self._open_file))
        self.root.bind("<Control-s>", lambda e: self._shortcut(self._save_manual))
        self.root.bind("<Control-Shift-S>", lambda e: self._shortcut(self._save_as))
        self.root.bind("<Control-t>", lambda e: self._shortcut(self._toggle_top))
        self.root.bind("<Control-m>", lambda e: self._shortcut(self._fold))
        self.root.bind("<Control-a>", self._select_all)

    @staticmethod
    def _shortcut(callback) -> str:
        callback()
        return "break"

    def _save_manual(self) -> None:
        if self._ensure_saved() and not self._dirty:
            self.status.configure(text="已保存", fg=MUTED)

    def _toggle_top(self) -> None:
        self.on_top.set(not self.on_top.get())
        self._apply_topmost()

    def _select_all(self, event: tk.Event) -> str | None:
        if event.widget is self.editor:
            self.editor.tag_add("sel", "1.0", "end-1c")
            self.editor.mark_set("insert", "1.0")
            return "break"
        return None

    def _fold(self) -> None:
        if self._folded:
            return
        if not self._ensure_saved():
            return
        self._last_normal_geometry = self.root.geometry()
        sw = self.root.winfo_screenwidth()
        sh = self.root.winfo_screenheight()
        y = min(max(self.root.winfo_y(), 40), max(40, sh - TAB_HEIGHT - 80))
        x = max(0, sw - TAB_WIDTH - 3)
        self.tab.geometry(f"{TAB_WIDTH}x{TAB_HEIGHT}+{x}+{y}")
        self._folded = True
        self.root.withdraw()
        self.tab.deiconify()
        self.tab.lift()
        self._schedule_settings_save()

    def _expand(self) -> None:
        if not self._folded:
            return
        self.tab.withdraw()
        self._folded = False
        self.root.geometry(self._last_normal_geometry)
        self.root.deiconify()
        self.root.attributes("-topmost", self.on_top.get())
        self.root.lift()
        self.editor.focus_set()
        self._schedule_settings_save()

    def _on_configure(self, event: tk.Event) -> None:
        if event.widget is self.root and not self._folded and self.root.state() == "normal":
            self._last_normal_geometry = self.root.geometry()
            self._schedule_settings_save()

    def _schedule_settings_save(self) -> None:
        if self._settings_job is not None:
            self.root.after_cancel(self._settings_job)
        self._settings_job = self.root.after(SETTINGS_SAVE_MS, self._save_settings)

    def _save_settings(self) -> None:
        self._settings_job = None
        settings = {
            "geometry": self._last_normal_geometry,
            "always_on_top": self.on_top.get(),
            "opacity": self.opacity,
            "current_file": self._store_path(self.current_file) if self.current_file else None,
            "recent_files": [self._store_path(p) for p in self.recent],
        }
        try:
            atomic_write(SETTINGS_FILE, json.dumps(settings, ensure_ascii=False, indent=2).encode("utf-8"))
        except OSError:
            # Preferences are optional; note save failures are handled separately.
            pass

    def _on_close(self) -> None:
        if not self._ensure_saved():
            if self._folded:
                self._expand()  # Expose the unsaved content rather than hiding it.
            return
        if self._settings_job is not None:
            self.root.after_cancel(self._settings_job)
            self._settings_job = None
        self._save_settings()
        self.tab.destroy()
        self.root.destroy()

    def run(self) -> None:
        self.root.mainloop()


if __name__ == "__main__":
    FloatingNotes().run()
