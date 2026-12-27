/* Release entry point of Wino.Mail.WinUI.exe. Windows hashes a complete .exe on every cold start and does not do
   that for a .dll, so the Native AOT image is Wino.Mail.WinUI.dll and this executable only calls its Main.
   See WinoBuildLauncher in build/Wino.Windows.targets. */
extern int __stdcall __managed__Main(int argc, unsigned short** argv);

int wmain(int argc, unsigned short** argv)
{
    return __managed__Main(argc, argv);
}
