# filter-cache-sets cost analysis

> **Historical, marked 2026-12-24.** Written on branch `filtered-grouping` before this work reached `master`. Line numbers and "current" code refer to that branch. The conclusion, not worth doing, still stands. Completion statuses are database items that users can edit, not an enum. See [ui-responsiveness.md](../ui-responsiveness.md) for what landed.

Investigation of whether precomputing `HashSet<string>` / `HashSet<Guid>` /
`HashSet<int>` once per `FilterMatcher` instance (the proposal in the
`filter-cache-sets` wayfinding ticket) would actually speed up
`FilterMatcher.IsFilterMatchingList` and friends.

Scope: read-only verification against current source on branch
`filtered-grouping`. All line numbers refer to
`source/Playnite/Database/GameDatabase_Filters.cs` unless noted.

Prerequisite context (already landed): `filter-matcher-reuse` made
`GetGameMatchesFilter` resolve a cached `FilterMatcher` instead of allocating
one per game. That work explicitly deferred the `filter-cache-sets` cost
question to this analysis (see `filter-matcher-reuse.md` "Handoff-to-human"
step 3). `FilterMatcher.Match(game)` is the hot path — it is called once per
game per `CollectionView.Refresh()`.

---

## Iteration-direction finding (the critical one)

**Verdict: the ticket's central premise is INVALIDATED for the ID path of
`IsFilterMatchingList`. HashSet-ing `filter.Ids` does NOT help it.**

The code (`GameDatabase_Filters.cs:387-407`):

```csharp
if (filter.Ids.HasItems())
{
    bool gameHasItemWithIdMatch(Guid filterId)
    {
        if (filterId == Guid.Empty)
            return gamePropertyIds == null || gamePropertyIds.Count == 0;
        return gamePropertyIds?.Contains(filterId) == true;   // <-- scan target
    }

    return filterSettings.UseAndFilteringStyle
        ? filter.Ids.All(gameHasItemWithIdMatch)              // <-- iteration source
        : filter.Ids.Any(gameHasItemWithIdMatch);
}
```

- **Iterated:** `filter.Ids` — the user's *selected* filter ids — via `.All` /
  `.Any`. This is the OUTER loop.
- **Linearly scanned (`Contains`):** `gamePropertyIds` — the *game's* id list
  (e.g. `game.GenreIds`). This is the INNER operation.

So the cost is `O(|filter.Ids| × |gamePropertyIds|)` per facet per game, and
**both** multiplicative factors are small in practice (see next section).

To make `Contains` O(1) you would have to build the `HashSet<Guid>` from
**`gamePropertyIds`** — i.e. one set *per game per facet*. That is exactly the
opposite of "built once per FilterMatcher instance." A `FilterMatcher` is
reused across all games (confirmed in `filter-matcher-reuse.md`); the game's id
lists are not known at matcher construction time. So the ticket's framing —
"precompute HashSet of the filter's selected id-lists, built once per
FilterMatcher" — would turn `filter.Ids.Any/All(...)` membership tests into
O(1), but **no such membership test exists in this method**: `filter.Ids` is
only ever iterated, never `Contains`-ed, in the ID path of
`IsFilterMatchingList`.

The ticket's wording ("turn IndexOf/Contains/Any over id lists … O(list) →
O(1)") misidentifies *which* list is scanned linearly. The scanned list is the
game's, not the filter's. Confirmed.

> Note on the AND path: `UseAndFilteringStyle` uses `filter.Ids.All(...)`.
> `All` is short-circuiting and the function returns false as soon as one
> selected id is missing from the game. With a handful of selected ids this is
> still `O(|filter.Ids| × |gamePropertyIds|)` worst case, but typically exits
> early. Not material to the HashSet question — HashSet of `filter.Ids` still
> helps nothing here.

---

## Realistic list sizes

How each list is populated, and how big it actually gets.

### `filter.Ids` (the filter's selected ids — `IdItemFilterItemProperties.Ids`)

- Type: `List<Guid>` (`source/Playnite/Settings/FilterSettings.cs:206`).
- Populated from the filter UI: `FilterSelectionBox.List_SelectionChanged` does
  `FilterProperties = new IdItemFilterItemProperties { Ids = ItemsList.GetSelectedIds() }`
  (`source/Playnite.DesktopApp/Controls/FilterSelectionBox.cs:126`).
- `GetSelectedIds()` returns the ids whose checkbox `Selected == true`
  (`source/Playnite/SelectableItem.cs:449-452`).
- The filter dropdown renders one checkbox per available item
  (`FilterSelectionBox.xaml` `PART_ItemsPanel` → per-item `CheckBox` template
  in `FilterSelectionBox.cs:41-47`). There is **no "Select All" button** in
  `FilterSelectionBox.xaml`, `FilterSelectionBox.cs`, `ComboBoxListBase.cs`,
  or `SelectableItem.cs` (grep-confirmed — zero `SelectAll` references).
- So every id in `filter.Ids` corresponds to a discrete manual click: open
  dropdown → locate item → check it. The user physically does this per id.

| Facet (IdItem)        | typical | worst-case realistic |
|-----------------------|---------|----------------------|
| Genre                 | 1–5     | ~20                  |
| Category              | 1–5     | ~50                  |
| Tag                   | 1–10    | ~100 (power user)    |
| Platform              | 1–3     | ~30                  |
| Feature               | 1–5     | ~30                  |
| Publisher / Developer | 1–3     | ~20                  |
| Series / AgeRating / Region | 1–2 | ~15               |

Thousands of ids is **not** reachable through the shipped UI. A serialized
preset could theoretically carry a huge list, but it would still be a list the
user deliberately authored id-by-id. Realistic worst case across all facets:
**low tens, occasional ~100 for tags.**

### `gamePropertyIds` (the game's ids — `game.GenreIds` etc.)

- Type: `List<Guid>` on the `Game` model. No fixed upper bound
  (`source/PlayniteSDK/Models/Game.cs:250,487,506,525,582,601,853,890,909`).
- User-edited per game. Typical game carries few of each.

| Facet (game list)     | typical | worst-case realistic |
|-----------------------|---------|----------------------|
| GenreIds              | 1–3     | ~10                  |
| CategoryIds           | 1–5     | ~20                  |
| TagIds                | 1–10    | ~50–100 (power user) |
| PlatformIds           | 1       | ~5 (multi-region / multi-store) |
| FeatureIds            | 0–5     | ~30 (feature-heavy entry) |
| Publisher/Developer   | 1–3     | ~10                  |
| Series/AgeRating/Region | 0–2   | ~10                  |

Tags are the only realistic blow-up vector on the game side, and even there
100 is extreme.

### Combined cost

Per facet per game: `O(|filter.Ids| × |gamePropertyIds|)`. With realistic
worst cases that is roughly `100 × 100 = 10_000` `Guid` equality comparisons
for the Tag facet — and that is the *extreme* end. Typical case is
single-digit × single-digit = a handful of comparisons. The `Match(game)` walk
runs this for ~12 IdItem facets, but most are `!filter.IsSet` and bail at line
360 before reaching the loops.

For context: the per-facet cost is dwarfed by the per-game overhead of the
`CollectionView` refresh itself (filtering is one phase among sort/group).
`filter-refresh-profile.md` is the right place for the actual numbers, but the
arithmetic alone shows this is not where refresh time goes.

---

## TEXT path

`IsFilterMatchingList` text path (`GameDatabase_Filters.cs:365-385`):

```csharp
bool gameHasItemWithStringMatch(string t)
    => gamePropertyObjects.Any(o => o.Name.Contains(t, StringComparison.InvariantCultureIgnoreCase));
return filterSettings.UseAndFilteringStyle
    ? filter.Texts.All(gameHasItemWithStringMatch)
    : filter.Texts.Any(gameHasItemWithStringMatch);
```

**Verdict: HashSet does NOT help. Inherently linear. Not optimizable by this ticket.**

- `Contains` here is the `string.Contains(string, StringComparison)` overload —
  a **substring** search, not equality. A `HashSet<string>` answers
  exact-equality queries only; it cannot answer "does any string in this set
  contain substring `t`." Building a set of `gamePropertyObjects` names, or of
  `filter.Texts`, helps neither.
- Cost is `O(|filter.Texts| × |gamePropertyObjects| × name-length)` — linear in
  every dimension. Both lists are small (text filter is usually one token;
  game property objects are the same small counts as the id lists above), so
  it is cheap in absolute terms, but a HashSet is simply the wrong tool.
- Confirmed: not optimizable by `filter-cache-sets`. The ticket should not
  claim the text path benefits.

(The sibling `IsFilterMatchingSingle` text path at line 333-341 calls
`filter.Texts.ContainsPartOfString(objectData.Name)`, which is the same
substring-any story — `ListExtensions.ContainsPartOfString`,
`source/PlayniteSDK/Extensions/ListExtensions.cs:191`. Same verdict: linear,
not set-optimizable.)

---

## IsFilterMatchingSingle

`GameDatabase_Filters.cs:326-349`:

```csharp
if (filter.Ids.HasItems())
{
    return filter.Ids.Contains(idData);   // <-- HERE Contains IS on filter.Ids
}
```

**This is the one place where HashSet-ing `filter.Ids` is structurally
correct**: the iteration/scan *is* over `filter.Ids` (via `List<Guid>.Contains`,
which is O(|filter.Ids|)). Replacing with a `HashSet<Guid>` would make this
single `Contains` O(1).

### Is it hot?

It is called from exactly two per-facet matchers, both inside the
`Match(game)` per-game walk (so both are "hot" in the sense of
called-per-game, but only when their filter `IsSet`):

- `MatchSource` (line 293) → `IsFilterMatchingSingle(filterSettings.Source, game.SourceId, game.Source)`.
- `MatchCompletionStatus` (line 273) → `IsFilterMatchingSingle(filterSettings.CompletionStatuses, game.CompletionStatusId, game.CompletionStatus)`.

Both `Source` and `CompletionStatuses` are single-valued on the game side
(`game.SourceId` is one Guid, `game.CompletionStatusId` is one Guid). So the
cost today is `O(|filter.Ids|)` per game — a single linear scan of the
selected Source/CompletionStatus ids, looking for one id.

**But `filter.Ids` for these two facets is realistically tiny:** the user
selects a handful of Sources or Completion Statuses (there are usually only a
few libraries, and ~5–6 CompletionStatus values total in the enum). Realistic
worst case: Source ≈ low tens (number of installed library plugins, almost
always <20); CompletionStatuses ≤ the enum cardinality (a single digit).
`List<Guid>.Contains` over ≤20 Guids is already sub-microsecond and the
`Contains` is one per game per facet.

**Verdict: structurally HashSet-correct, but the lists are too small for it to
matter.** The same shape also appears inline in `MatchLibrary` (line 220:
`filterSettings.Library.Ids.Contains(game.PluginId)`) — same verdict:
HashSet-correct, but `Library.Ids` is the set of selected library plugins
(handful), so the win is negligible.

A secondary subtlety: `IsFilterMatchingSingle` is `static`. To cache a
`HashSet` for it you'd either make it non-static (give it access to a matcher
field) or pass the set in. Either is a small refactor for no measurable gain
at these sizes.

---

## Enum/score paths

### `MatchEnumField` (`GameDatabase_Filters.cs:311-317`)

```csharp
return enumFilter.Values.Contains(enumFieldValue);
```

`enumFilter.Values` is `List<int>` (`FilterSettings.cs:114-115`). `Contains`
is on `Values`, so a `HashSet<int>` would make it O(1). But `Values` is
bounded by the enum's cardinality, and every relevant enum is tiny:

| Enum               | File                              | Values |
|--------------------|-----------------------------------|--------|
| `ScoreGroup`       | `PlayniteSDK/Models/ScoreGroup.cs`| 11     |
| `PlaytimeCategory` | `PlayniteSDK/Models/PlaytimeCategory.cs` | 7 |
| `InstallSizeGroup` | `PlayniteSDK/Models/InstallSizeGroup.cs` | 9 |
| `PastTimeSegment`  | `PlayniteSDK/Models/PastTimeSegment.cs` (used for LastActivity / RecentActivity / Added / Modified) | 7 |

`MatchEnumField` callers: `MatchPlaytime`, `MatchInstallSize`, `MatchLastActivity`,
`MatchRecentActivity`, `MatchDateAdded`, `MatchDateModified` (lines 261-281).
All bounded by ≤9 selected buckets. `List<int>.Contains` over ≤9 ints is a
handful of comparisons; the HashSet fixed overhead (allocate, hash, store
buckets) is larger than the linear scan it would replace.

### `IsScoreFilterMatching` (`GameDatabase_Filters.cs:412-418`)

```csharp
return filter.Values?.Contains((int)score) == true;
```

Same shape, same enum (`ScoreGroup`, ≤11). `MatchUserScore` /
`MatchCommunityScore` / `MatchCriticScore` (lines 283-287).

**Verdict: HashSet-correct in shape, pointless in practice.** `Values` can
never exceed ~11 ints. Linear scan is faster than HashSet lookup at this size
(no hashing overhead). Not optimizable by `filter-cache-sets`.

(Also note `MatchReleaseYear`, lines 248-258: `filterSettings.ReleaseYear.Values.Contains(...)`
over `List<string>` of selected year strings — this is the **only** filter
where the "enum-like" Values list is *unbounded*, because years are free-form
strings. A power user could select dozens of years. Even there, the realistic
count is low and the per-game cost is one `List<string>.Contains` call; it is
not a reported hot spot. Mentioned for completeness; out of scope for this
ticket's `HashSet<Guid>`/`HashSet<int>` framing in any case.)

---

## Verdict

**The ticket's optimization premise is invalid for its named target.** The
headline claim — precompute `HashSet` of the filter's selected id-lists once
per `FilterMatcher` to turn "O(list)" checks into "O(1)" in
`IsFilterMatchingList` — does not hold, because in `IsFilterMatchingList` the
linear `Contains` is on the *game's* list (`gamePropertyIds`), not on
`filter.Ids`. `filter.Ids` is only iterated (`.All`/`.Any`), never
`Contains`-ed. A `HashSet<Guid>` of `filter.Ids` is therefore never queried by
this method. Making the scan O(1) would require building a per-game set of
`gamePropertyIds` — the opposite of a once-per-matcher cache, and not what the
ticket proposes.

Per-path summary:

| Path                          | HashSet-correct shape? | Hot?            | List size realistic | Worth doing? |
|-------------------------------|------------------------|-----------------|---------------------|--------------|
| `IsFilterMatchingList` ID     | **NO** (scans game's list, not filter's) | yes (per-game) | both lists: handful–~100 | **No** — premise wrong |
| `IsFilterMatchingList` TEXT   | NO (substring Contains, not equality) | yes             | small               | **No** — inherently linear |
| `IsFilterMatchingSingle`      | yes                    | yes (per-game, only when Source/CompletionStatus filter set) | ≤20 | **No** — too small to matter |
| `MatchLibrary` (inline)       | yes                    | yes (when Library filter set) | handful of plugins | **No** — too small |
| `MatchEnumField`              | yes                    | yes (6 facets)  | ≤9 (enum-bounded)   | **No** — HashSet overhead > linear at ≤9 |
| `IsScoreFilterMatching`       | yes                    | yes (3 facets)  | ≤11 (enum-bounded)  | **No** — same |
| `MatchReleaseYear` (string)   | yes (shape)            | yes (when set)  | unbounded but realistically low | out of ticket scope; not a reported hot spot |

**Which paths genuinely benefit, and only if which list is large?** Only the
paths whose `Contains` is literally on `filter.Ids` / `filter.Values`:
`IsFilterMatchingSingle`, `MatchLibrary`, `MatchEnumField`,
`IsScoreFilterMatching`. And each only benefits if that specific list is
large. In every case the list is realistically tiny (enum-bounded, or
hand-clicked UI selection). The facet that scales most — Tags — is exactly the
one routed through `IsFilterMatchingList`, where the ticket's premise is
backwards.

**Is there a cheap correct version worth doing?** No good one under the
ticket's "cache once per matcher" shape. The only structurally-correct
win for `IsFilterMatchingList` would be a per-game scratch `HashSet<Guid>`
built from `gamePropertyIds` inside `Match(game)` and reused across facets —
but (a) that is a different, larger change than the ticket describes, (b) it
only pays off when `gamePropertyIds` is large, which in practice means "this
game has a lot of tags," a narrow case, and (c) `Match(game)` already bails
out of most facets early so reuse across facets is limited. Even then the
absolute numbers (≤10k Guid comparisons in the extreme tag case, sub-microsecond)
don't justify the complexity.

**Recommendation: CLOSE as not-worth-it.** The premise is wrong for the named
target (`IsFilterMatchingList` ID path), the text path is unoptimizable by
sets, and every other path that *would* be set-correct operates on lists too
small (enum-bounded ≤11, or hand-clicked UI selection) for a HashSet to beat
`List.Contains`. The earlier `filter-matcher-reuse` work already removed the
one real allocator from this path. If future profiling (against the
`filter-refresh-profile` baseline) ever flags a specific facet as hot, the
fix shape is per-game scratch sets, not per-matcher cached sets — file that as
a new, differently-scoped ticket if and when a measurement demands it.
