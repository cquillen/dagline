# The journal's names are written in code

Every name a journal line holds is written in the code as a literal: each entry kind's discriminator, each entry property, and each stored enum value. Renaming a C# member therefore cannot change the file. The version 1 journals checked in beside the tests cover every entry kind and every ending, and a change that adds an entry kind or a field adds a fixture covering it.

A journal outlives the release that wrote it: a later Dagline must list and continue it, its earlier successes and its checkpoints included (ADR 0007, ADR 0009). Before this, the entry kinds had explicit discriminators, but the properties and the enum values took their names from the C# members, through a camel-case policy and a string enum converter. A rename of a record parameter or of a status, made for the code's sake, would have changed what the next release wrote, and a release reading an older journal would no longer have found the field. One fixture, a journal as 0.1.0 wrote it, guarded only the entry kinds and endings that it happened to hold.

Three rules follow.

1. **Every property has an explicit JSON name.** Each parameter of an entry record carries its name in a `JsonPropertyName` attribute, and the naming policy decides nothing.
2. **Every stored enum value has an explicit name.** A status, a failure kind and a run outcome are written through one converter each, holding a fixed map from value to name. Writing a value the map does not name is a fault in Dagline and throws. On reading, a name the map does not hold reads as the string enum converter always read it, so a line written before the names were pinned, or by hand, still reads.
3. **A new entry kind or field brings a version 1 fixture.** The fixtures in `tests/Dagline.Tests/CompatibilityJournals` are one journal exactly as 0.1.0 wrote it, whose run was incomplete, and five more written by runs on a fixed clock: one complete, one stopped over two runs, one whose run died, one whose run was unrecorded, and one torn in its last line. Between them they hold every entry kind and every ending, and each is listed and continued by `JournalCompatibilityTests`.

## Considered options

- **Names taken from members, with the policy in a comment**, as before. Rejected: the file is one rename away from a silent break, and nothing fails until a user's journal will not continue.
- **A hand-written serialiser.** Rejected: more code for the same guarantee, and it gives up the source-generated context that reads and writes journals without reflection, which keeps `Dagline` trim- and AOT-safe.
- **Fixtures alone.** Rejected: a fixture guards reading what an earlier release wrote, not what this release writes. A field written under a new name that nothing reads back, such as a failed task's failure kind, which no later run or listing shows, passes every fixture.

## Consequences

- A rename of a C# member, a record parameter or an enum value changes nothing on disk. A change to a name on disk is a change to a literal, which shows in the diff, and would leave the journals already written unreadable, or misread, by the release that makes it.
- What this release writes is guarded by the pinned names and by `JournalTests`, which reads each line a run writes and checks it holds only the fields its entry declares. What earlier releases wrote is guarded by the fixtures.
- A fixture stands for what a release wrote, so it is never regenerated to match later code.
- `JournalLine` in `tests/Dagline.TestSupport` stays the only test helper that knows the line format. A test that plants what no release writes, such as a version or an outcome that a run never records, rewrites the text of the file itself.
- The `cap` field keeps its name, although the glossary lists "cap" under _Avoid_ for the max running tasks: the name is fixed by the format, and the parameter can now be renamed without touching it.
