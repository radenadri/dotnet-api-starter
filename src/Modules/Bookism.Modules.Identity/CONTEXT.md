# Identity — Domain Glossary

## Terms

- **Member (User)**: A registered person who can authenticate into Bookism. A Member has a unique username, optional email, role, and active status.
- **Role**: An authorization level assigned to a Member (`admin` or `user`) governing administrative catalog privileges.
- **Active Account**: A Member whose `IsActive` flag is enabled. Deactivated Members are barred from signing in or introspecting their session.
- **Session**: An authenticated period initiated by credential verification and invalidated upon sign-out or deactivation.
