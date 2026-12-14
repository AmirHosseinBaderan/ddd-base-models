---
name: git-commit
description: Commits changes in small, focused commits using the create/update/delete prefix convention. Use when the user asks to commit, save changes to git, or when a task is finished and the user wants it committed.
---

# Git Commit

Commits in the house style of this repo: one logical change per commit, message
prefixed with exactly one lowercase `create:` / `update:` / `delete:`.

## 1. Inspect

```bash
git status
git diff          # unstaged
git diff --cached # staged
```

Never commit blindly. Check `.gitignore` first (it is the stock VisualStudio
gitignore): never commit secrets, `.env` files, `*.user`, local settings,
`bin/`/`obj/` output, `.nupkg` files, or generated files. Note: `.idea/` folders
and some `bin/`/`obj/` paths have been committed accidentally in this repo's
history — check `git status` carefully so you don't add more.

## 2. Group the changes

Commit file by file, or as groups of closely related files forming one logical
change — for example a handler plus its test, or `IBaseCud.cs` + `BaseCud.cs` +
`IFluentCud.cs` + `FluentCud.cs` for one CUD operation, or a `.csproj` package
version bump together with the matching other `.csproj`. Never mix unrelated
changes. Never make a single "commit everything" commit unless the whole diff
is genuinely one logical change.

## 3. Stage precisely

```bash
git add <file>    # per file or per group — never `git add .` / `git add -A`
git diff --cached # review before every commit
```

## 4. Choose the prefix

Every message starts with exactly one lowercase prefix, a colon, and a space:

- `create:` — new files or functionality added from scratch
- `update:` — changes to existing files, including fixes and refactors
- `delete:` — removed files or functionality

If a commit mixes kinds, split it; if impossible, use the prefix of the main intent.

## 5. Write the message

`<prefix>: <short description>` — English, imperative mood, lowercase after the
prefix, no trailing period, subject at most 72 characters, describing what and
why. Add a body only when the reason is not obvious from the subject.

This repo's recent history also contains looser variants (`update : implement test`,
`Update QueryExtension.cs`, `Create README.md`); use the exact `create:` / `update:` /
`delete:` form above for new commits.

## 6. Examples (real files from this repo)

```
create: fluent base cud
create: specification pattern
create: dto profile
update: change cud class actions
update: support list for dto
delete: remove obsolete query extension overload
```

## 7. Commit and verify

```bash
git commit -m "<message>"
git log --oneline -n <count>   # confirm history reads cleanly
```

## 8. Safety rules

- Never run `git push`, `git commit --amend`, `git rebase`, or `git reset --hard`
  unless the user explicitly asks.
- Never use `--no-verify`.
- If build or tests are broken, tell the user before committing (run the
  `verify-feature` skill first when in doubt).
- Leave generated `bin/`/`obj/` and `.idea/` artifacts unstaged; if already
  tracked and modified by a build, restore them (`git restore <path>`) or leave
  them out of the commit and say so.

## Checklist

- [ ] Changes grouped into logical commits, not one blob
- [ ] Only intended files staged (`git diff --cached` reviewed); no `git add .`
- [ ] Prefix correct (`create:` / `update:` / `delete:`, lowercase)
- [ ] Message format followed (≤72 chars, imperative, no trailing period)
- [ ] No secrets, local settings, `bin/`/`obj/`, `.idea/`, or generated files committed
- [ ] `git log --oneline` confirms clean history; nothing pushed
