# lx

- AppKit only, no SwiftUI.
- Run `just install` only when asked.
- Use the names from `GLOSSARY.md`; add new parts to it.
- Update `docs/behaviour.md` with every behaviour change.
- The Windows port lives in `windows/` (C#/.NET 8 WPF, no extra UI frameworks);
  keep both platforms behaving the same.
- Test it with `cd windows && dotnet test`.
