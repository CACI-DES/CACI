# CACI_Life Project Instructions

- **Role**: Public ministry portal (`caci.life`) and multi-tenant congregation microsites (`*.caci.life`).
- **Data Access**: Direct Dapper (`SqlConnectionFactory`) + `IMemoryCache` against `db_a92200_caci`.
- **Auth**: `CACI_Shared_Auth` cookie on `.caci.life` with `SqlDataProtectionXmlRepository`. Google OAuth (`/api/auth/google-callback` in `Program.cs`) delegates to `Features\Identity\Services\AuthRepository.cs` (`ValidateExternalUserByEmailAsync`); **does not auto-provision**.

## Features (read `Features\<Name>\MEMORY.md` before searching)
- `Communication` — Contact, Bible Study Request, Study With Us, Documents On Demand, SpamGuard
- `Congregations` — Multi-site dynamic microsites (`CongregationHome`, `CongregationDirectory`, etc.)
- `Discovery` — Spiritual Gifts discovery assessment
- `Email` — SMTP/Email service & templates
- `Events` — Public events/conference display & schedules
- `Giving` — 3-tier Stripe & external giving (`GivingStripeService`)
- `Home` — Main `caci.life` homepage & time helpers
- `Identity` — `AuthRepository`, `SqlDataProtectionXmlRepository`, MeetTheCaci/Ministry/History pages
- `MinisterialApplication` — Online ministerial credential application
- `SEO` — Dynamic page SEO settings
- `SiteMedia` — Dynamic media/video slot service
- `Theology` — 12 Foundations, 4 Keys, 4 Pillars, Sabbath, What We Believe, LessonReader
- `Volunteers` — Volunteer survey & PDF report
