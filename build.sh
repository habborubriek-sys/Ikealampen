#!/bin/sh
# Bouwt tegen de referentie-assemblies van .NET Framework 4.7.2 (zit in Windows 10/11)
R=/usr/lib/mono/4.7.2-api
mcs -target:winexe -out:IkeaLampen.exe -win32icon:app.ico -optimize+ -langversion:6 -sdk:4.7.2 -nostdlib -warnaserror- \
 -r:$R/mscorlib.dll -r:$R/System.dll -r:$R/System.Core.dll -r:$R/System.Windows.Forms.dll -r:$R/System.Drawing.dll \
 -r:$R/System.Web.Extensions.dll -r:$R/System.Security.dll src/*.cs
