# Context Map — Bookism

Bookism is organized into three bounded contexts with explicit ownership boundaries and no direct cross-context data coupling.

| Context | Responsibility | Context Glossary |
| :--- | :--- | :--- |
| **Identity** | Account registration, credential verification, session lifecycle, and role assignment | [src/Modules/Bookism.Modules.Identity/CONTEXT.md](src/Modules/Bookism.Modules.Identity/CONTEXT.md) |
| **Catalog** | Book inventory, authors, publishers, categories, formats, and reading progress | [src/Modules/Bookism.Modules.Catalog/CONTEXT.md](src/Modules/Bookism.Modules.Catalog/CONTEXT.md) |
| **Todos** | Personal reading-related tasks owned by an individual reader | [src/Modules/Bookism.Modules.Todos/CONTEXT.md](src/Modules/Bookism.Modules.Todos/CONTEXT.md) |

## Context Relationships

- **Identity → Catalog** (*Customer-Supplier / Auth Claims*): Identity issues authenticated Principal claims (`MemberId`, `Role`). Catalog enforces administrative write restrictions based on those claims without querying Identity's store.
- **Identity → Todos** (*Customer-Supplier / Owner Reference*): Identity provides the `MemberId` (`UserId`) claim. Todos stores `UserId` as an opaque external identifier to scope task ownership.
- **Catalog ↔ Todos**: Independent contexts with zero direct dependency.
