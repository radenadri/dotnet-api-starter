# Catalog — Domain Glossary

## Terms

- **Book**: The central catalog item representing a publication with bibliographic metadata (ISBN-10, ISBN-13, language, rating) and personal reading state (`status`, `progress`, `currentPage`, `dateStarter`, `dateFinished`).
- **Author**: A writer attributed to one or more Books.
- **Publisher**: An organization responsible for publishing a Book.
- **Category**: A subject classification applied to one or more Books.
- **Format**: The physical or digital medium of a Book (e.g., Hardcover, Paperback, Ebook).
- **Soft Delete**: Marking a Book as retired (`DeletedAt`) so it is excluded from active catalog queries without destroying historical records.
