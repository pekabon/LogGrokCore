# LogGrokMore

LogGrokMore is a log viewer for Windows.
It is based on [LogGrokCore](https://github.com/pekabon/LogGrokCore).

## What it does

LogGrokMore opens large log files and helps you find the lines that matter. You can filter the lines, search them, mark them, and run correlation rules that show alerts in the log.

- Opens one or more large log files. The load makes an index of the fields of each log format.
- Several log formats. Each format is a regular expression with named groups (`LogFormats` in `appsettings.yaml`).
- Filters the lines by the indexed fields.
- Searches in the open log.
- Marks lines and goes back to a marked line.
- Colors the lines with rules. Each rule is a regular expression. The Settings window has an editor for the rules.
- A Light theme and a Dark theme. The Settings window selects the theme.
- Correlation rules in the Sigma format. The alerts pane shows the alerts. A click on an alert goes to the line of the log.
- Optional crash dumps through Windows Error Reporting.

## Requirements

- Windows.
- The zip `win-x64` needs the .NET 10 Desktop Runtime.
- A build needs the .NET SDK 10.

## Download

A release has three files:

- `LogGrokCore-<version>-win-x64.zip` needs the .NET 10 Desktop Runtime.
- `LogGrokCore-<version>-win-x64-selfcontained.zip` needs no runtime.
- `SHA256SUMS.txt` has the SHA256 of the two zip files.

A push of a tag `v*` makes a release.
Unpack a zip and start `LogGrokCore.exe`.

## Build and run

Build the solution:

```
dotnet build LogGrokCore.sln
```

Run the application:

```
dotnet run --project LogGrokCore
```

You can also start the built executable.

## Command line

The application accepts one or more log file paths. It opens each file. It skips a path that does not exist and writes a warning to the log. The argument parser is in `LogGrokCore\Bootstrap\EntryPoint.cs` and `LogGrokCore\Bootstrap\App.xaml.cs`.

Two flags control the Windows Error Reporting crash dumps. A flag works only as the single argument. The application changes the setting and exits:

- `EnableWerOnly` turns the crash dumps on.
- `DisableWerOnly` turns the crash dumps off.

## Configuration

The settings file is `appsettings.yaml`.

The file is in the folder of the executable, next to `LogGrokCore.exe`. The source of the file is `LogGrokCore/appsettings.yaml` in the repository. The build copies it to the output folder (`LogGrokCore.csproj`, `CopyToOutputDirectory`). The release zip has the file in the folder of the executable. The application does not create the file.

The application reads the file at the start. It reads the file again when the content changes. A change of `DebugSettings` needs a restart of the application.

The root key of the file is `Settings`. The sections are:

| Section | Content |
| --- | --- |
| `LogFormats` | The log formats. |
| `ColorSettings` | The rules of the line colors (`Rules`). |
| `ViewSettings` | The theme (`Theme`). |
| `CorrelationSettings` | The correlation settings: `Enabled`, `AutoRun`, `RulesFolder`, and the disabled rules (`DisabledRules`). |
| `DebugSettings` | The crash dumps: `EnableCrashDumps` and `MaxDumpsCount`. |

The Settings window changes the theme, the correlation settings, and the rules of the line colors.

The data directory of the application is `%LOCALAPPDATA%\LogGrok2\Data`. It holds the files of the application:

- `layout.settings` has the layout of the panes.
- `AutocompleteCache.json` has the cache of the search.
- `Dumps` has the crash dumps.
- `rules` has the rule files of the correlator when `RulesFolder` is empty.

## Correlation rules

The correlator runs Sigma rules on the lines of an open log. A rule file is YAML in the Sigma format. One file can hold several rules. A line `---` separates two rules.

### Where the rule files go

The setting `Settings:CorrelationSettings:RulesFolder` in `appsettings.yaml` names the folder of the rule files.

- An empty setting selects the folder `rules` in the data directory: `%LOCALAPPDATA%\LogGrok2\Data\rules`.
- A relative path is relative to the application directory, the folder of `LogGrokCore.exe`.
- An absolute path is used as it is.

The loader reads all `*.yaml` and `*.yml` files of the folder and of its subfolders. The loader creates the folder when it does not exist. The application reads the rule files when a run of the rules starts. Without `AutoRun`, start a run with the button of the alerts pane. With `Settings:CorrelationSettings:AutoRun: true`, the application starts a run when it opens a log. The setting `Settings:CorrelationSettings:Enabled` turns the correlation rules on and off. The Settings window has both switches.

### How a rule reads a log

A field is a group name of the log format regex. The names are case-insensitive: a group `Message` of the format is the field `message` of a rule. A field does not need to be in `IndexedFields` of the format.

The comparison of a value with the text of a field ignores the case.

The time of an event comes from the `time` component of the log format. A format with a date works. A format with a time of day only also works.

A rule with a field that no group of the format has gives an error. The engine does not run that rule.

### Base rule

A base rule has a `detection` key. The other keys of a base rule:

| Key | Content |
| --- | --- |
| `title` | The text of the alert. |
| `id` | The id of the rule. A correlation rule uses it in the list `rules`. |
| `name` | A second name of the rule. A correlation rule can use it in the list `rules`. |
| `status` | The status of the rule in the Sigma format, for instance `stable`. |
| `level` | The level of the alert, for instance `low`, `high`, or `critical`. |
| `condition` | How the selections combine. See "Condition". |

The detection contains `keywords` and named selections.

**Named selection.** A selection has a name and maps fields to values. The `condition` key uses the name. All the fields of a selection must match. A modifier after the name of a field changes the comparison:

- `field: value` matches the whole text of the field.
- `field|contains: value` matches a part of the text of the field.
- `field|startswith: value` matches the start of the text of the field.
- `field|endswith: value` matches the end of the text of the field.
- `field|re: value` matches a regular expression.

A field can have a list of values. The field matches when one of the values matches.

**Keywords.** `keywords` is a list of patterns. A pattern can have the wildcards `*` (any text) and `?` (one character). A pattern matches the whole line. A line matches the rule when at least one pattern matches. The keywords apply only when the rule has no `condition` key.

### Condition

The `condition` key of a base rule combines the selections:

- `selection_a and selection_b`: the two selections match.
- `selection_a or selection_b`: at least one of the two selections matches.
- `not selection_a`: the selection does not match.
- Parentheses group the parts, as in `(selection_a or selection_b) and not selection_c`.
- `all of them`: all the selections match.
- `N of them`: at least N selections match, as in `1 of them`.

With no `condition` key, a line matches when all the selections match.

### Correlation rule

A correlation rule has a `correlation` key with these sub-keys:

| Sub-key | Content |
| --- | --- |
| `type` | `event_count`, `value_count`, `temporal`, or `temporal_ordered`. |
| `rules` | The ids or the names of the base rules. |
| `group-by` | The fields that separate the events into groups. |
| `timespan` | An integer with a unit `s`, `m`, `h`, or `d`. |
| `condition` | An operator `gt`, `gte`, `lt`, `lte`, `eq`, or `neq` with an integer. The count types `event_count` and `value_count` need this key. |
| `field` | The field for the count. The type `value_count` needs this key. |
| `x-reset-rules` | Base rules that reset the state of a temporal correlation. Only the types `temporal` and `temporal_ordered` accept this key. |

The keys `title`, `id`, `name`, `status`, and `level` have the same meaning as in a base rule.

Each type counts in its own way and makes an alert at its own moment:

| Type | What the engine counts | When the engine makes an alert |
| --- | --- | --- |
| `event_count` | The lines that match a base rule of the list, in one group. | When the count of the lines meets the condition. |
| `value_count` | The different values of `field` in the lines that match a base rule of the list, in one group. | When the count of the different values meets the condition. |
| `temporal` | The base rules of the list that matched a line, in one group. The order of the lines has no effect. | When each base rule of the list has matched one line. |
| `temporal_ordered` | The base rules of the list that matched a line, in one group and in the order of the list. | When the last base rule of the list has matched its line. |

The four types share these rules:

- A group is one combination of the values of the fields in `group-by`. Each group counts on its own.
- The `timespan` starts with the first line of a count. A line that comes more than the `timespan` later ends that count. The lines that follow start a new count.
- After an alert of `event_count` or `value_count`, the count starts again.
- In the types `temporal` and `temporal_ordered`, a line that matches a rule of `x-reset-rules` ends the wait with no alert. The count types ignore `x-reset-rules`.

An alert has the title and the level of the correlation rule, the group, and the lines of the events.

### Template

The template is one file with a base rule and a correlation rule. The rules need a log format with the groups `Time`, `Component`, and `Message`. The first format in `appsettings.yaml` has these groups. Copy the template in a file `timeout.yaml` in the folder of the rule files.

```yaml
title: Message contains timeout
id: 6f1c2a3b-4d5e-4f60-9a7b-8c1d2e3f4a01
name: msg_timeout
status: stable
level: low
detection:
  selection:
    Message|contains: timeout
  condition: selection
---
title: Timeout storm in a component
id: 8b2f3a4c-5d6e-4f70-9a8b-9c2d3e4f5a02
name: timeout_storm
status: stable
level: high
correlation:
  type: event_count
  rules:
    - msg_timeout
  group-by:
    - Component
  timespan: 1m
  condition: gte 20
```

The base rule matches a line whose message contains `timeout`. The correlation rule makes an alert when one component has 20 lines that match the base rule in one minute, and the alert has these lines.

### Limits

The correlator does not support:

- The field modifiers `cidr`, `base64`, `base64offset`, `all`, and `case sensitive`.
- The conditions `N of <prefix>*`.
- The correlation types `value_sum`, `value_avg`, and `value_percentile`.
- Aliases.
- A run on a log that grows.

## Tests

Run all tests with this command:

```
dotnet test LogGrokCore.sln
```

The solution has three test projects:

- `LogGrokCore.Tests`
- `LogGrokCore.Data.Tests`
- `LogGrokCore.Correlator.Tests`
