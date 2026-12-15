#!/usr/bin/env bash
# Checks a built APK of the hybrid app: it has what self-updating needs (permissions, background job,
# install result receiver) and nothing unexpected, and, when given, the expected version.
# Prints the signing certificate fingerprint. Used by the CI and Release workflows.
#
# Usage: tools/check-apk.sh <apk> [versionCode versionName]
set -euo pipefail
apk=$1
tools=$(ls -d "${ANDROID_HOME:?ANDROID_HOME must point to the Android SDK}"/build-tools/* | sort -V | tail -1)
fail() { echo "::error::$*"; exit 1; }

badging=$("$tools/aapt2" dump badging "$apk")
head -1 <<<"$badging"
permissions=$(grep "^uses-permission:" <<<"$badging" | sed -E "s/.*name='([^']+)'.*/\1/" | sort)
echo "$permissions"

expected="android.permission.ACCESS_NETWORK_STATE
android.permission.CAMERA
android.permission.INTERNET
android.permission.RECEIVE_BOOT_COMPLETED
android.permission.REQUEST_INSTALL_PACKAGES
android.permission.UPDATE_PACKAGES_WITHOUT_USER_ACTION
com.barcodeloc.hybrid.DYNAMIC_RECEIVER_NOT_EXPORTED_PERMISSION"
# Debug builds also get INTERNET added by the build; release builds must have exactly this list.
if [ "$permissions" != "$expected" ]; then
  echo "Expected:"; echo "$expected"
  fail "The APK's permissions are not the expected ones (see above). Update tools/check-apk.sh if the change is intended."
fi

manifest=$("$tools/aapt2" dump xmltree --file AndroidManifest.xml "$apk")
grep -q 'com.barcodeloc.hybrid.UpdateJobService' <<<"$manifest" || fail "The APK lacks the background update job."
grep -q 'InstallResultReceiver' <<<"$manifest" || fail "The APK lacks the install result receiver."
grep -q 'allowBackup(0x01010280)=false' <<<"$manifest" || fail "Android backup must stay off (allowBackup=false)."

if [ $# -ge 3 ]; then
  grep -q "versionCode='$2'" <<<"$badging" || fail "The APK's versionCode is not $2."
  grep -q "versionName='$3'" <<<"$badging" || fail "The APK's versionName is not $3."
fi

digest=$("$tools/apksigner" verify --print-certs "$apk" 2>/dev/null | grep -i 'certificate SHA-256 digest')
echo "$digest"
if [ -n "${GITHUB_STEP_SUMMARY:-}" ]; then echo "- APK signer: \`${digest##*: }\`" >> "$GITHUB_STEP_SUMMARY"; fi
echo "APK check passed."
