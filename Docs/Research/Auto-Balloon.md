# Auto Balloon

The evidence behind `inventor_auto_balloon` (`Source/InventorMcp.Server/McpTools/InventorTool.AutoBalloon.cs`).

## Sources

The rules come from two production implementations:

- An iLogic rule that makes shop drawings, in a production rule library. It gave the side selection from the part's
  outline, the attach point nearest that side, the walk of the occurrences, and the removal of a repeated item number.
- The drawing engine of a separate project, in its own repository. It gave the attach point chain on null, the median
  start of a packed group, the swap of neighbors whose leaders cross, and the per-occurrence curve query.

## Decisions

- **No API method.** `inventor_api_lookup` finds no auto-balloon member. The tool adds each balloon with
  `Sheet.Balloons.Add`.
- **Delete the view's balloons first.** The user asked for this: auto-ballooning a view replaces all of its balloons,
  also those added by hand. Balloons of other views stay.
- **Sides.** The user asked that the tool select the side of each part by default, and that the user can limit the
  sides. `sides` limits them.
- **Room on each side.** The first live run put two balloons outside the sheet, because the view was close to the
  sheet edge. A side is now used only when the space to the border, or to another view beside that side, is at least
  the offset plus the balloon radius.
- **Walk every sub-assembly, then remove repeats.** Inventor gives the item number only after `Balloons.Add`. The tool
  adds the balloon, reads `ItemNumber`, deletes a repeat, and then moves the other balloons together again.
- **Arrowheads clear of other parts.** An arrowhead landed on the end of a post that lies on a rail's top edge, 0.00 in
  from the rail. A straight curve now offers points at 0.5, 0.3, 0.7, 0.15 and 0.85 of its length, and the tool takes
  the best point that is at least 0.1 in (the layout check's clearance) from the curves of the other parts it scanned.
  When no point is clear, it keeps the best one and names the part in `unclearArrowheads`.
- **Time limit.** The scan stops after 6 s and aborts the transaction with no change, because a snippet runs on
  Inventor's main thread. The shop rule took about 5 s for the curve scan of a large production assembly.

## Live checks, Inventor 2025.4

Test assembly: a plate, two rails, two brackets (a Normal sub-assembly of a post and a tab) and five bolts, on an
11 x 8.5 in sheet with a front view (VIEW1) and a projected top view (VIEW2).

| Run | Result |
| --- | --- |
| VIEW1, all sides | The tab's balloon showed the bracket's item, the same as the post, and was removed. Two balloons were outside the sheet. |
| VIEW1, all sides, with the room check | Deleted the balloons of the first run, did not use Left (too little room), and put the plate and rail balloons on the right. All on the sheet. |
| VIEW1, `sides` Bottom | Balloons packed on the bottom, no crossing leader. The bottom rail was selected as the instance nearest the side. |
| Transaction abort | A failed snippet after the start of the transaction left the balloons as they were. |

- A bolt balloon attached to a full circle, through `CenterPoint`.
- `inventor_drawing_layout` flagged the post's arrowhead as attached to `Post.ipt`, while the balloon names
  `Bracket.iam`. That was a false issue: the check compared only the part file. It now compares every file on the
  occurrence path.

### Through the packed server

The same test assembly, through `inventor_auto_balloon` from Claude Code:

| Run | Result | Layout check |
| --- | --- | --- |
| VIEW1, all sides | The same sides as the snippet run. | 1 issue: the post's arrowhead on the rail. The false sub-assembly issues were gone. |
| VIEW1, all sides, with the clear arrowheads | The post's arrowhead moved to its side edge, the rail's to 0.85 of its top edge. | 0 issues |
| VIEW2, after VIEW1 | None placed: each item had a balloon on VIEW1, and each repeat was removed. | |
| VIEW1, `balloonStyle` 'No Such Style' | Refused with the names of the balloon styles of the drawing. | |
| VIEW1, `sides` Bottom, `balloonStyle` 'Balloon (ISO)' | Balloons on the bottom, with the size and spacing of that style. | 0 issues |
| VIEW1, the bracket set to Phantom | The post and the tab got their own items, and no repeat was removed. | 0 issues |

The VIEW2 run named the removed tab balloon in `unclearArrowheads`. That list now names only the balloons that stay.
That change is unit tested, but not yet run live.

Not yet checked: a view of more than a few hundred parts against the 6 s limit, and a drawing that is not open, which
the tool opens visible.
