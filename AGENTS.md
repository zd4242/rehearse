# Project Context
This is a dotnet project using Avalonia and Reactive UI, intended to help users practice music.

# Guidelines
- Prefer solutions that follow good practices and result in cleaner code, over whatever the simplest solution is.
- Ideally focus on solving the root issue of a problem rather than just treating the symptoms.
- When it makes sense to (e.g. doesn't overly complicate something simple), refactor logic to be shared instead of duplicating it.
- For `if` statements with a single statement afterwards, move that statement to the following line instead of on a single line.
- When debugging a bug, consider if any debug statements (and their output) would help you better understand what is not working correctly.
- Only leave comments if they are concise and explain a somewhat complicated or not immediately apparent section of code, and don't leave comments if it is only relevant to explain or highlight the recent set of changes that were made.
- The global usings file contains the following:

```csharp
global using Avalonia;
global using Avalonia.Controls;
global using System;
global using System.Collections.Generic;
global using System.Linq;
global using System.Threading.Tasks;
```

# Git Workflow
- When you finish a task, automatically commit your changes with a clear, concise commit message, and **do not push** unless explicitly asked.
- Assume multiple agent sessions may be working in this repository simultaneously:
  - Check `git status` before staging and **never** run `git add -A`, `git add .`, or `git commit -a`. Only stage the specific files you intentionally created or modified for your task.
  - Review `git diff --cached` before committing to ensure no unrelated changes from other sessions are included.
  - Never revert, stash, overwrite, or clean up uncommitted changes in files you did not modify.
  - If a file you need to edit already has uncommitted changes from another session, avoid overwriting unrelated edits; if your changes directly overlap or conflict, stop and ask the user how to proceed.
  - Do not switch branches, amend commits, rebase, or run destructive git commands (e.g., `git reset --hard`, `git checkout --`, `git clean`) unless explicitly requested.
