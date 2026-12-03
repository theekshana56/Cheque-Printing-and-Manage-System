Releasing the Mac version
=========================

ONE TIME (on the Mac you build with)
1. Install the .NET 10 SDK and Xcode (or just: xcode-select --install).
2. Join the Apple Developer Program (company account) and make a
   "Developer ID Application" certificate (Xcode > Settings > Accounts > Manage Certificates > +).
   Check it is there:   security find-identity -v -p codesigning
   It shows:            "Developer ID Application: C-Range (PVT) LTD (ABCDE12345)"
3. Make an app-specific password at https://account.apple.com (Sign-In and Security), then save it once:
   xcrun notarytool store-credentials cheque-notary --apple-id you@example.com --team-id ABCDE12345
4. In Terminal, in the ChequeSystem folder:   chmod +x installer/mac/build-mac.sh

EACH RELEASE
On the Mac:
   export DEVELOPER_ID="Developer ID Application: C-Range (PVT) LTD (ABCDE12345)"
   export NOTARY_PROFILE="cheque-notary"
   ./installer/mac/build-mac.sh 0.8.0 both
   -> installer-output/ChequeSystem-Mac-0.8.0-arm64.dmg and ...-x64.dmg

Copy the two .dmg files to installer-output on the Windows PC, put update-private.key
from the USB stick into the ChequeSystem folder, then:
   .\installer\release-mac.ps1 -Version 0.8.0 -Notes "What is new"
Take update-private.key out again afterwards. Never put it on the Mac or in git.

Macs then find it in Settings > Program updates.
