@echo off
setlocal
if "%ZIG_BIN%"=="" set ZIG_BIN=zig
"%ZIG_BIN%" cc -target arm-linux-gnueabi.2.28 %*
