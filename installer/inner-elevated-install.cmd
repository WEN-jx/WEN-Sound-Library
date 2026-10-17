@echo off
msiexec /i "E:\WorkBuddy Ai\2026-10-13-14-53-41\installer\WEN-Sound-Library-1.0.0.msi" /qn /l*v "E:\WorkBuddy Ai\2026-10-13-14-53-41\installer\install-verify-20261016.log"
echo MSIEXEC_EXIT=%ERRORLEVEL% > "E:\WorkBuddy Ai\2026-10-13-14-53-41\installer\exitcode-20261016.txt"
