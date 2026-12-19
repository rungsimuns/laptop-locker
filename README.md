# Laptop Locker

Tiny Windows tray app that locks the keyboard and touchpad/mouse. Toggle with **Ctrl+Shift+F11**; a minimal overlay shows the current mode.

## Download

Grab **LaptopLocker.exe** from the [latest release](https://github.com/rungsimuns/laptop-locker/releases/latest) and run it — no install needed (Windows 10/11, uses the built-in .NET Framework 4.x).

The exe isn't code-signed, so Windows SmartScreen may warn on first launch: click **More info → Run anyway**.

## Build

```
build.cmd
```

Uses the C# compiler bundled with .NET Framework 4.x — no SDK required. Produces `LaptopLocker.exe`.

## Use

- **Ctrl+Shift+F11** — lock / unlock (the only key combo that works while locked).
- Tray icon (red = locked): Lock now, Start with Windows, Exit.

## Notes

- Uses low-level keyboard/mouse hooks, so external mice are locked too.
- Ctrl+Alt+Del can't be blocked — use it with Task Manager as an emergency exit.
- Input to elevated (admin) windows isn't blocked unless the app itself runs as admin.

## License

[MIT](LICENSE)
