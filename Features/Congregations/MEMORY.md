# Feature Memory: CACI_Life / Congregations

## Purpose
Multi-tenant dynamic congregation microsites (`*.caci.life` and `/churches/{slug}`), directory, teachings, feasts, and fellowship inquiries.

## Key Files
- `Layout/` (`CongregationLayout.razor`, `CongregationNav.razor`, `CongregationFooter.razor`)
- `Pages/` (`CongregationHome.razor`, `CongregationDirectory.razor`, `CongregationConnect.razor`, `CongregationFeasts.razor`, `CongregationTeachings.razor`, etc.)
- `Queries/` (`GetHomeDataQuery.cs`, `GetFeastsQuery.cs`, `GetFoundationsQueries.cs`, `GetStudiesQueries.cs`)
- `Commands/SubmitInquiryCommand.cs`, `Shared/` (`CongregationSeoHead.razor`, `MarkdownView.razor`, etc.)

## Database Tables
`CACI.Churches`, `CACI.FellowshipInquiries`
