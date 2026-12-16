# Versioning of the Station Pack Format

The format has its own version, `major.minor`, separate from the tools.

- A **minor** version only adds optional fields or new accepted values. An older tool can read a newer minor: it ignores fields it does not know, with a warning.
- A **major** version may change or remove anything. A tool refuses a major version it does not know.
- Each game backend states which major versions it reads.

While ACROL itself is at version 0.x, 1.0 is a draft and may change without a new number.
