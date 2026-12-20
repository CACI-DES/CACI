# Feature Memory: CACI_Life / Giving

## Purpose
3-tier online tithes & offerings (External GivingUrl, Congregation-specific Stripe Connect account, or Central CACI Stripe fallback).

## Key Files
- `Pages/Giving.razor`, `Pages/GivingSuccess.razor`
- `Services/GivingStripeService.cs`, `GivingRepository.cs`, `GivingReportService.cs`
- `Models/GivingAccount.cs`, `Models/OnlineGiving.cs`

## Database Tables
`dbo.Online_Givings`, `dbo.Online_Giving_Accounts`, `CACI.Churches` (`GivingUrl`, `StripeAccountId`)
