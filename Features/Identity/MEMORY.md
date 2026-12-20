# Feature Memory: CACI_Life / Identity

## Purpose
Shared authentication repository, SQL DataProtection XML key store (for `CACI_Shared_Auth` SSO), and public CACI identity/about pages.

## Key Files
- `Features/Identity/Services/AuthRepository.cs` (`ValidateExternalUserByEmailAsync`, password validation against `CACI.AspNetUsers`)
- `Features/Identity/Services/SqlDataProtectionXmlRepository.cs` (shared cookie encryption keys)
- `Features/Identity/Models/AuthModels.cs`
- `Program.cs` (lines 253–308) — `/api/auth/google-callback`, `BuildAuthPrincipal`
- Public pages: `MeetTheCaci.razor`, `Ministry.razor`, `OurHistory.razor`

## Current Auth & Provisioning Rules
- **Google OAuth**: Uses `"GoogleExternal"` scheme -> `AuthRepository.ValidateExternalUserByEmailAsync(email)`.
- **Auto-Provisioning**: **DISABLED**. Rejects any Google user not already present and approved in `CACI.AspNetUsers`.
- **Google Workspace Domain/Groups**: **NOT YET INTEGRATED**.
