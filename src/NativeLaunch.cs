using System;
using System.IO;
using System.Runtime.InteropServices;
using System.ComponentModel;
static class NativeLaunch{
 [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct SHELLEXECUTEINFO{
 public uint cbSize,fMask;public IntPtr hwnd;
 [MarshalAs(UnmanagedType.LPWStr)]public string lpVerb,lpFile,lpParameters,lpDirectory;
 public int nShow;public IntPtr hInstApp,lpIDList;
 [MarshalAs(UnmanagedType.LPWStr)]public string lpClass;
 public IntPtr hkeyClass;public uint dwHotKey;public IntPtr hIcon,hProcess;}
 [DllImport("shell32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool ShellExecuteEx(ref SHELLEXECUTEINFO info);
 public static void Open(string path,IntPtr parent){var info=new SHELLEXECUTEINFO{cbSize=(uint)Marshal.SizeOf(typeof(SHELLEXECUTEINFO)),fMask=0x400,hwnd=parent,lpFile=path,lpDirectory=Directory.Exists(path)?path:Path.GetDirectoryName(path),nShow=1};if(!ShellExecuteEx(ref info))throw new Win32Exception(Marshal.GetLastWin32Error());}
}
