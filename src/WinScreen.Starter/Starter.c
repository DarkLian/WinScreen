// What the administrator sign-in task starts: WinScreen.exe beside this program, with an environment of its own.
// The task runs as administrator without asking, and the person's environment is theirs to change (and any of their
// programs can run the task), so variables .NET reads before WinScreen's code runs (a profiler, startup hooks, other
// runtime settings) would load their code with administrator rights. Only plain values WinScreen needs go through;
// system paths come from Windows itself.
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <shlobj.h>
#include <wchar.h>

#define ENVIRONMENT_SIZE 16384

static wchar_t environment[ENVIRONMENT_SIZE];
static size_t used;

static int Add(const wchar_t *name, const wchar_t *value)
{
    size_t needed = wcslen(name) + 1 + wcslen(value) + 1;
    if (value[0] == 0 || used + needed + 1 >= ENVIRONMENT_SIZE) return 0;
    used += (size_t)swprintf(environment + used, ENVIRONMENT_SIZE - used, L"%ls=%ls", name, value) + 1;
    return 1;
}

static void Keep(const wchar_t *name)
{
    wchar_t value[1024];
    DWORD length = GetEnvironmentVariableW(name, value, 1024);
    if (length > 0 && length < 1024) Add(name, value);
}

static void KnownFolder(const wchar_t *name, REFKNOWNFOLDERID id, const wchar_t *below)
{
    PWSTR path = NULL;
    if (SUCCEEDED(SHGetKnownFolderPath(id, 0, NULL, &path)))
    {
        wchar_t value[MAX_PATH * 2];
        swprintf(value, MAX_PATH * 2, L"%ls%ls", path, below);
        Add(name, value);
    }
    CoTaskMemFree(path);
}

int WINAPI wWinMain(HINSTANCE instance, HINSTANCE previous, PWSTR arguments, int show)
{
    (void)instance; (void)previous; (void)show;
    wchar_t self[MAX_PATH * 2], program[MAX_PATH * 2], folder[MAX_PATH * 2], windows[MAX_PATH], value[MAX_PATH * 2];
    DWORD length = GetModuleFileNameW(NULL, self, MAX_PATH * 2);
    if (length == 0 || length >= MAX_PATH * 2) return 1;
    wcscpy_s(folder, MAX_PATH * 2, self);
    wchar_t *slash = wcsrchr(folder, L'\\');
    if (slash == NULL) return 1;
    *slash = 0;
    swprintf(program, MAX_PATH * 2, L"%ls\\WinScreen.exe", folder);
    if (GetSystemWindowsDirectoryW(windows, MAX_PATH) == 0) return 1;

    Add(L"SystemRoot", windows);
    Add(L"windir", windows);
    swprintf(value, MAX_PATH * 2, L"%ls\\System32\\cmd.exe", windows);
    Add(L"ComSpec", value);
    swprintf(value, MAX_PATH * 2, L"%ls\\System32;%ls;%ls\\System32\\Wbem", windows, windows, windows);
    Add(L"Path", value);
    Add(L"PATHEXT", L".COM;.EXE;.BAT;.CMD");
    KnownFolder(L"USERPROFILE", &FOLDERID_Profile, L"");
    KnownFolder(L"APPDATA", &FOLDERID_RoamingAppData, L"");
    KnownFolder(L"LOCALAPPDATA", &FOLDERID_LocalAppData, L"");
    KnownFolder(L"TEMP", &FOLDERID_LocalAppData, L"\\Temp");
    KnownFolder(L"TMP", &FOLDERID_LocalAppData, L"\\Temp");
    KnownFolder(L"ProgramData", &FOLDERID_ProgramData, L"");
    KnownFolder(L"ALLUSERSPROFILE", &FOLDERID_ProgramData, L"");
    KnownFolder(L"ProgramFiles", &FOLDERID_ProgramFiles, L"");
    KnownFolder(L"PUBLIC", &FOLDERID_Public, L"");
    Keep(L"USERNAME");
    Keep(L"USERDOMAIN");
    Keep(L"COMPUTERNAME");
    Keep(L"NUMBER_OF_PROCESSORS");
    Keep(L"PROCESSOR_ARCHITECTURE");
    Keep(L"OS");
    environment[used] = 0;

    // The arguments as given (--helper), after this program's own name.
    static wchar_t line[32768];
    swprintf(line, 32768, L"\"%ls\" %ls", program, arguments == NULL ? L"" : arguments);
    STARTUPINFOW startup = {0};
    startup.cb = sizeof startup;
    PROCESS_INFORMATION started = {0};
    if (!CreateProcessW(program, line, NULL, NULL, FALSE, CREATE_UNICODE_ENVIRONMENT | CREATE_NO_WINDOW, environment,
            folder, &startup, &started))
        return 2;
    CloseHandle(started.hThread);
    CloseHandle(started.hProcess);
    return 0;
}
