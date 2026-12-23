@echo off
setlocal
rem Git dziala w zwyklym srodowisku uzytkownika (logowanie do GitHuba), dlatego bez project-env.cmd.
rem Jedna linia w nawiasie: cmd.exe wczytuje ja w calosci, zanim zmiana galezi podmieni ten plik.
(powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\branch.ps1" %* & exit /b)
