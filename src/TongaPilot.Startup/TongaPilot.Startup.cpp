// Native lite-edition startup shell. This program must not depend on .NET:
// it is the only code that can explain a missing runtime before the managed
// launcher starts. Normal starts hand off to the managed payload and exit so
// the launcher directory is not held open during a directory-swap update.
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#ifndef UNICODE
#define UNICODE
#endif
#ifndef _UNICODE
#define _UNICODE
#endif
#define _WIN32_WINNT 0x0601

#include <windows.h>
#include <commctrl.h>
#include <shellapi.h>

#include <cstdlib>
#include <cwchar>
#include <string>
#include <vector>

#pragma comment(lib, "comctl32.lib")
#pragma comment(lib, "shell32.lib")
#pragma comment(lib, "advapi32.lib")
#pragma comment(lib, "user32.lib")

namespace
{
    constexpr int kCommandOpenDotNet = 100;
    constexpr int kCommandOpenFull = 101;
    constexpr wchar_t kDotNetDownloadUrl[] = L"https://dotnet.microsoft.com/download/dotnet/8.0";
    constexpr wchar_t kFullReleaseUrl[] = L"https://github.com/OldCat-CN/Tonga-Pilot/releases";
    constexpr wchar_t kManagedLauncherRelativePath[] = L"runtime\\app\\TongaPilotLauncher.exe";

    struct UiStrings
    {
        const wchar_t* windowTitle;
        const wchar_t* mainInstruction;
        const wchar_t* content;
        const wchar_t* openDotNetButton;
        const wchar_t* openFullButton;
        const wchar_t* dotnetOpened;
        const wchar_t* fullOpened;
        const wchar_t* stillMissing;
        const wchar_t* openFailedPrefix;
        const wchar_t* dialogErrorTitle;
        const wchar_t* dialogErrorText;
        const wchar_t* launchErrorTitle;
        const wchar_t* launchErrorText;
    };

    constexpr UiStrings kChinese
    {
        L"Tonga-Pilot lite 无法启动",
        L"需要安装 .NET Runtime 8（x64）",
        L"lite 版需要本机已安装的 x64 .NET Runtime 8 或更高版本。\n未检测到可用的运行时，因此暂时无法启动。",
        L"打开 .NET 官方下载页\n安装适用于 x64 Windows 的 .NET Runtime 8 或更高版本",
        L"打开发布页下载 full 版\nfull 版已包含 .NET，无需另行安装",
        L"已在浏览器打开 .NET 官方下载页。\n安装完成后，请点击“重试”。",
        L"已在浏览器打开发布页。\n请下载文件名以 -win-x64-full.zip 结尾的 full 版。",
        L"仍未检测到可用的 x64 .NET Runtime 8 或更高版本。\n请确认安装的是 x64 的 .NET Runtime，而不是其他架构或仅安装了 SDK。",
        L"无法打开浏览器。请手动访问以下地址：\n",
        L"Tonga-Pilot lite 无法启动",
        L"无法显示 .NET Runtime 检查对话框。请安装 x64 .NET Runtime 8 或更高版本，或从 Tonga-Pilot Releases 页面下载 full 版。",
        L"Tonga-Pilot lite 无法启动",
        L"无法启动启动器主体。请重试；若仍然失败，请从 Tonga-Pilot Releases 页面重新下载。",
    };

    constexpr UiStrings kEnglish
    {
        L"Tonga-Pilot lite could not start",
        L"Install .NET Runtime 8 (x64)",
        L"The lite edition requires an installed x64 .NET Runtime 8 or later.\nNo usable runtime was found, so the launcher cannot start yet.",
        L"Open the official .NET download page\nInstall .NET Runtime 8 or later for x64 Windows",
        L"Open the release page for the full edition\nThe full edition includes .NET; no separate installation is needed",
        L"The .NET download page was opened in your browser.\nAfter installing the runtime, select Retry.",
        L"The release page was opened in your browser.\nDownload the full package whose file name ends in -win-x64-full.zip.",
        L"No usable x64 .NET Runtime 8 or later was found yet.\nMake sure you installed the x64 .NET Runtime, not another architecture or only the SDK.",
        L"Could not open the browser. Open this address manually:\n",
        L"Tonga-Pilot lite could not start",
        L"Could not show the .NET Runtime check dialog. Install x64 .NET Runtime 8 or later, or download the full edition from the Tonga-Pilot Releases page.",
        L"Tonga-Pilot lite could not start",
        L"Could not start the managed launcher. Try again; if it still fails, download a fresh package from the Tonga-Pilot Releases page.",
    };

    const UiStrings& SelectUi()
    {
        return PRIMARYLANGID(GetUserDefaultUILanguage()) == LANG_CHINESE ? kChinese : kEnglish;
    }

    std::wstring ReadEnvironment(const wchar_t* name)
    {
        const DWORD needed = GetEnvironmentVariableW(name, nullptr, 0);
        if (needed == 0)
            return {};

        std::wstring value(needed, L'\0');
        const DWORD written = GetEnvironmentVariableW(name, value.data(), needed);
        if (written == 0 || written >= needed)
            return {};
        value.resize(written);
        return value;
    }

    std::wstring ReadRegistryString(HKEY root, const wchar_t* keyPath, const wchar_t* valueName)
    {
        DWORD type = 0;
        DWORD bytes = 0;
        if (RegGetValueW(root, keyPath, valueName, RRF_RT_REG_SZ, &type, nullptr, &bytes) != ERROR_SUCCESS ||
            bytes == 0)
        {
            return {};
        }

        std::wstring value(bytes / sizeof(wchar_t), L'\0');
        if (RegGetValueW(root, keyPath, valueName, RRF_RT_REG_SZ, &type, value.data(), &bytes) != ERROR_SUCCESS)
            return {};
        while (!value.empty() && value.back() == L'\0')
            value.pop_back();
        return value;
    }

    bool HasUsableRuntimeInRoot(const std::wstring& rawRoot)
    {
        if (rawRoot.empty())
            return false;

        std::wstring root = rawRoot;
        if (root.back() != L'\\' && root.back() != L'/')
            root.push_back(L'\\');
        const std::wstring shared = root + L"shared\\Microsoft.NETCore.App";
        const std::wstring pattern = shared + L"\\*";

        WIN32_FIND_DATAW entry{};
        const HANDLE search = FindFirstFileW(pattern.c_str(), &entry);
        if (search == INVALID_HANDLE_VALUE)
            return false;

        bool found = false;
        do
        {
            if ((entry.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) == 0 ||
                wcscmp(entry.cFileName, L".") == 0 ||
                wcscmp(entry.cFileName, L"..") == 0 ||
                wcschr(entry.cFileName, L'-') != nullptr)
            {
                continue;
            }

            int major = 0;
            int minor = 0;
            int patch = 0;
            if (swscanf_s(entry.cFileName, L"%d.%d.%d", &major, &minor, &patch) != 3 || major < 8)
                continue;

            const std::wstring coreclr = shared + L"\\" + entry.cFileName + L"\\coreclr.dll";
            if (GetFileAttributesW(coreclr.c_str()) != INVALID_FILE_ATTRIBUTES)
            {
                found = true;
                break;
            }
        } while (FindNextFileW(search, &entry));

        FindClose(search);
        return found;
    }

    bool HasUsableDotNet()
    {
        std::vector<std::wstring> roots;
        const auto addRoot = [&roots](std::wstring root)
        {
            if (root.empty())
                return;
            for (const auto& existing : roots)
            {
                if (_wcsicmp(existing.c_str(), root.c_str()) == 0)
                    return;
            }
            roots.push_back(std::move(root));
        };

        addRoot(ReadEnvironment(L"DOTNET_ROOT_X64"));
        addRoot(ReadEnvironment(L"DOTNET_ROOT"));
        constexpr wchar_t kInstallKey[] = L"SOFTWARE\\dotnet\\Setup\\InstalledVersions\\x64";
        addRoot(ReadRegistryString(HKEY_LOCAL_MACHINE, kInstallKey, L"InstallLocation"));
        addRoot(ReadRegistryString(HKEY_CURRENT_USER, kInstallKey, L"InstallLocation"));
        const auto addDefaultRoot = [&addRoot](const wchar_t* name)
        {
            const std::wstring base = ReadEnvironment(name);
            if (!base.empty())
                addRoot(base + L"\\dotnet");
        };
        addDefaultRoot(L"ProgramFiles");
        addDefaultRoot(L"ProgramW6432");

        for (const auto& root : roots)
        {
            if (HasUsableRuntimeInRoot(root))
                return true;
        }
        return false;
    }

    bool OpenExternalUrl(const wchar_t* url)
    {
        const HINSTANCE result = ShellExecuteW(
            nullptr, L"open", url, nullptr, nullptr, SW_SHOWNORMAL);
        return reinterpret_cast<INT_PTR>(result) > 32;
    }

    void UpdateDialogContent(HWND dialog, const std::wstring& text)
    {
        SendMessageW(
            dialog, TDM_UPDATE_ELEMENT_TEXT, TDE_CONTENT, reinterpret_cast<LPARAM>(text.c_str()));
    }

    void ReportOpenResult(
        HWND dialog, const UiStrings& ui, const wchar_t* url, const wchar_t* successText)
    {
        if (OpenExternalUrl(url))
        {
            UpdateDialogContent(dialog, successText);
            return;
        }

        std::wstring failed = ui.openFailedPrefix;
        failed += url;
        UpdateDialogContent(dialog, failed);
    }

    HRESULT CALLBACK MissingRuntimeCallback(
        HWND dialog,
        UINT notification,
        WPARAM wParam,
        LPARAM,
        LONG_PTR callbackData)
    {
        const auto& ui = *reinterpret_cast<const UiStrings*>(callbackData);
        if (notification != TDN_BUTTON_CLICKED)
            return S_OK;

        if (wParam == kCommandOpenDotNet)
        {
            ReportOpenResult(dialog, ui, kDotNetDownloadUrl, ui.dotnetOpened);
            return S_FALSE;
        }
        if (wParam == kCommandOpenFull)
        {
            ReportOpenResult(dialog, ui, kFullReleaseUrl, ui.fullOpened);
            return S_FALSE;
        }
        if (wParam == IDRETRY)
        {
            if (HasUsableDotNet())
                return S_OK;
            UpdateDialogContent(dialog, ui.stillMissing);
            return S_FALSE;
        }
        return S_OK;
    }

    HRESULT ShowMissingRuntimeDialog(const UiStrings& ui, int& selectedButton)
    {
        const TASKDIALOG_BUTTON buttons[] =
        {
            { kCommandOpenDotNet, ui.openDotNetButton },
            { kCommandOpenFull, ui.openFullButton },
        };

        TASKDIALOGCONFIG config{};
        config.cbSize = sizeof(config);
        config.dwFlags = TDF_ALLOW_DIALOG_CANCELLATION | TDF_USE_COMMAND_LINKS;
        config.dwCommonButtons = TDCBF_RETRY_BUTTON | TDCBF_CLOSE_BUTTON;
        config.pszWindowTitle = ui.windowTitle;
        config.pszMainIcon = TD_WARNING_ICON;
        config.pszMainInstruction = ui.mainInstruction;
        config.pszContent = ui.content;
        config.cButtons = ARRAYSIZE(buttons);
        config.pButtons = buttons;
        config.nDefaultButton = kCommandOpenDotNet;
        config.pfCallback = MissingRuntimeCallback;
        config.lpCallbackData = reinterpret_cast<LONG_PTR>(&ui);

        int selected = IDCLOSE;
        const HRESULT result = TaskDialogIndirect(&config, &selected, nullptr, nullptr);
        if (SUCCEEDED(result))
            selectedButton = selected;
        return result;
    }

    std::wstring QuoteArgument(const wchar_t* argument)
    {
        if (*argument != L'\0' && wcspbrk(argument, L" \t\n\v\"") == nullptr)
            return argument;

        std::wstring quoted;
        quoted.push_back(L'"');
        size_t backslashes = 0;
        for (const wchar_t* cursor = argument;; ++cursor)
        {
            if (*cursor == L'\\')
            {
                ++backslashes;
            }
            else if (*cursor == L'"')
            {
                quoted.append(backslashes * 2 + 1, L'\\');
                quoted.push_back(L'"');
                backslashes = 0;
            }
            else if (*cursor == L'\0')
            {
                quoted.append(backslashes * 2, L'\\');
                quoted.push_back(L'"');
                break;
            }
            else
            {
                quoted.append(backslashes, L'\\');
                backslashes = 0;
                quoted.push_back(*cursor);
            }
        }
        return quoted;
    }

    bool ShouldWaitForChild(int argumentCount, LPWSTR* arguments)
    {
        if (arguments == nullptr)
            return false;
        for (int index = 1; index < argumentCount; ++index)
        {
            if (_wcsicmp(arguments[index], L"--ui-smoke-test") == 0 ||
                _wcsicmp(arguments[index], L"--apply-update") == 0)
            {
                return true;
            }
        }
        return false;
    }

    DWORD RunManagedLauncher()
    {
        const UiStrings& ui = SelectUi();
        const auto showLaunchError = [&ui]()
        {
            MessageBoxW(nullptr, ui.launchErrorText, ui.launchErrorTitle, MB_OK | MB_ICONERROR);
        };

        std::vector<wchar_t> modulePath(32768, L'\0');
        const DWORD moduleCapacity = static_cast<DWORD>(modulePath.size());
        const DWORD moduleLength = GetModuleFileNameW(nullptr, modulePath.data(), moduleCapacity);
        if (moduleLength == 0 || moduleLength >= moduleCapacity)
        {
            showLaunchError();
            return 1;
        }

        std::wstring executable(modulePath.data(), moduleLength);
        const size_t separator = executable.find_last_of(L"\\/");
        if (separator == std::wstring::npos)
        {
            showLaunchError();
            return 1;
        }
        const std::wstring directory = executable.substr(0, separator);
        const std::wstring appDirectory = directory + L"\\runtime\\app";
        const std::wstring managedPath = directory + L"\\" + kManagedLauncherRelativePath;
        if (GetFileAttributesW(managedPath.c_str()) == INVALID_FILE_ATTRIBUTES)
        {
            showLaunchError();
            return 1;
        }

        int argumentCount = 0;
        LPWSTR* arguments = CommandLineToArgvW(GetCommandLineW(), &argumentCount);
        if (arguments == nullptr)
        {
            showLaunchError();
            return 1;
        }
        const bool waitForChild = ShouldWaitForChild(argumentCount, arguments);

        std::wstring commandLine = QuoteArgument(managedPath.c_str());
        for (int index = 1; index < argumentCount; ++index)
        {
            commandLine.push_back(L' ');
            commandLine += QuoteArgument(arguments[index]);
        }
        LocalFree(arguments);

        std::vector<wchar_t> mutableCommandLine(commandLine.begin(), commandLine.end());
        mutableCommandLine.push_back(L'\0');
        STARTUPINFOW startup{};
        startup.cb = sizeof(startup);
        PROCESS_INFORMATION process{};
        if (!CreateProcessW(
                managedPath.c_str(),
                mutableCommandLine.data(),
                nullptr,
                nullptr,
                FALSE,
                0,
                nullptr,
                appDirectory.c_str(),
                &startup,
                &process))
        {
            showLaunchError();
            return 1;
        }

        CloseHandle(process.hThread);
        if (!waitForChild)
        {
            CloseHandle(process.hProcess);
            return 0;
        }

        const DWORD wait = WaitForSingleObject(process.hProcess, INFINITE);
        DWORD exitCode = 1;
        if (wait == WAIT_OBJECT_0)
            GetExitCodeProcess(process.hProcess, &exitCode);
        CloseHandle(process.hProcess);
        return exitCode;
    }
}

int APIENTRY wWinMain(HINSTANCE, HINSTANCE, PWSTR, int)
{
    if (HasUsableDotNet())
        return static_cast<int>(RunManagedLauncher());

    const UiStrings& ui = SelectUi();
    for (;;)
    {
        int selected = IDCLOSE;
        const HRESULT result = ShowMissingRuntimeDialog(ui, selected);
        if (FAILED(result))
        {
            MessageBoxW(nullptr, ui.dialogErrorText, ui.dialogErrorTitle, MB_OK | MB_ICONERROR);
            return 1;
        }
        if (HasUsableDotNet())
            return static_cast<int>(RunManagedLauncher());
        if (selected == IDCLOSE || selected == IDCANCEL)
            return 0;
    }
}
