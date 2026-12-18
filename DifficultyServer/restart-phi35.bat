@echo off
for /f "tokens=5" %%a in ('netstat -ano ^| findstr :5050 ^| findstr LISTENING') do taskkill /F /PID %%a
set DREADFALL_DIFFICULTY_MODEL=phi3.5:3.8b-mini-instruct-q4_K_M
cd /d "C:\Users\Khushi\Documents\DREADFALL\DifficultyServer"
start "DifficultyServer-phi3.5" cmd /k node server.js
