// FilesSaveDialog.cpp: implementazione di CFilesSaveDialog

#include "pch.h"
#include "FilesSaveDialog.h"
#include <shlobj.h>
#include <iostream>
#include <fstream>
#include <cstdio>
#include <locale>
#include <codecvt>

//#define SYSTEMDIALOG

// CFilesSaveDialog

CComPtr<IFileSaveDialog> GetSystemDialog()
{
	WCHAR comdlg32Path[MAX_PATH];
	ExpandEnvironmentStringsW(L"%WINDIR%\\System32\\comdlg32.dll", comdlg32Path, MAX_PATH - 1);

	// Loading the library directly bypasses the registry, so the lookup cannot re-enter this class
	HINSTANCE lib = CoLoadLibrary(comdlg32Path, false);
	if (!lib)
		return nullptr;

	auto dllGetClassObject = (HRESULT(WINAPI*)(REFCLSID, REFIID, LPVOID*))GetProcAddress(lib, "DllGetClassObject");
	if (!dllGetClassObject)
		return nullptr;

	CComPtr<IClassFactory> pClassFactory;
	if (FAILED(dllGetClassObject(CLSID_FileSaveDialog, IID_IClassFactory, (void**)&pClassFactory)) || !pClassFactory)
		return nullptr;

	CComPtr<IFileSaveDialog> systemDialog;
	if (FAILED(pClassFactory->CreateInstance(NULL, IID_IFileSaveDialog, (void**)&systemDialog)))
		return nullptr;

	//CoFreeLibrary(lib);
	return systemDialog;
}

namespace
{
	// The Files picker is user driven, so this only bounds a picker that never completes
	constexpr DWORD PickerTimeoutMs = 5 * 60 * 1000;

	// Returns true once the picker signalled completion, false when it can no longer do so
	bool WaitForPicker(HANDLE closeEvent, HANDLE process)
	{
		HANDLE handles[2] = { closeEvent, process };
		DWORD handleCount = process ? 2 : 1;
		ULONGLONG deadline = GetTickCount64() + PickerTimeoutMs;

		for (;;)
		{
			ULONGLONG now = GetTickCount64();
			if (now >= deadline)
				return false;

			DWORD result = MsgWaitForMultipleObjectsEx(handleCount, handles, (DWORD)(deadline - now), QS_ALLINPUT, 0);

			if (result == WAIT_OBJECT_0)
				return true;

			// The picker process is gone without having completed the request
			if (process && result == WAIT_OBJECT_0 + 1)
				return false;

			if (result == WAIT_OBJECT_0 + handleCount)
			{
				// The host process stays responsive while the picker is up
				MSG msg;
				while (PeekMessage(&msg, 0, 0, 0, PM_REMOVE))
				{
					TranslateMessage(&msg);
					DispatchMessage(&msg);
				}
				continue;
			}

			return false;
		}
	}
}

std::string wstring_to_utf8_hex(const std::wstring& input)
{
	std::string output;

	int cbNeeded = WideCharToMultiByte(CP_UTF8, 0, input.c_str(), -1, NULL, 0, NULL, NULL);
	if (cbNeeded > 0)
	{
		char* utf8 = new char[cbNeeded];
		if (WideCharToMultiByte(CP_UTF8, 0, input.c_str(), -1, utf8, cbNeeded, NULL, NULL) != 0)
		{
			for (char* p = utf8; *p; p++)
			{
				char onehex[5];
				sprintf_s(onehex, sizeof(onehex), "%%%02.2X", (unsigned char)*p);
				output.append(onehex);
			}
		}

		delete[] utf8;
	}

	return output;
}

std::wstring str2wstr(const std::string& str)
{
	int cbNeeded = MultiByteToWideChar(CP_UTF8, 0, &str[0], (int)str.size(), NULL, 0);
	if (cbNeeded > 0)
	{
		std::wstring wstrTo(cbNeeded, 0);
		MultiByteToWideChar(CP_UTF8, 0, &str[0], (int)str.size(), &wstrTo[0], cbNeeded);
		return wstrTo;
	}

	return L"";
}

template <typename T>
CComPtr<T> AsInterface(CComPtr<IFileSaveDialog> dialog)
{
	CComPtr<T> dialogInterface;
	dialog->QueryInterface<T>(&dialogInterface);
	return dialogInterface;
}

CFilesSaveDialog::CFilesSaveDialog()
{
	_fos = FOS_PATHMUSTEXIST;
	_dialogEvents = NULL;

	// Every call is mirrored onto the real dialog so a request can be handed over unchanged
	_systemDialog = GetSystemDialog();

	TCHAR tempPath[MAX_PATH];
	GetTempPath(MAX_PATH, tempPath);
	TCHAR tempName[MAX_PATH];
	if (GetTempFileName(tempPath, L"fsd", 0, tempName) != 0)
		_outputPath = tempName;

	(void)SHGetKnownFolderItem(FOLDERID_Documents, KF_FLAG_DEFAULT_PATH, NULL, IID_PPV_ARGS(&_initFolder));
}

HRESULT CFilesSaveDialog::ShowSystemDialog(HWND hwndOwner)
{
	if (!_systemDialog)
		return HRESULT_FROM_WIN32(ERROR_CANCELLED);

	return _systemDialog->Show(hwndOwner);
}

void CFilesSaveDialog::FinalRelease()
{
	_systemDialog.Release();
	_initFolder.Release();
	_dialogEvents.Release();
	DeleteFile(_outputPath.c_str());
}

HRESULT __stdcall CFilesSaveDialog::SetSite(IUnknown* pUnkSite)
{
	if (_systemDialog)
	{
	return AsInterface<IObjectWithSite>(_systemDialog)->SetSite(pUnkSite);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::GetSite(REFIID riid, void** ppvSite)
{
	if (_systemDialog)
	{
	return AsInterface<IObjectWithSite>(_systemDialog)->GetSite(riid, ppvSite);
	}
	return E_NOTIMPL;
}

HRESULT __stdcall CFilesSaveDialog::EnableOpenDropDown(DWORD dwIDCtl)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->EnableOpenDropDown(dwIDCtl);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::AddMenu(DWORD dwIDCtl, LPCWSTR pszLabel)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->AddMenu(dwIDCtl, pszLabel);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::AddPushButton(DWORD dwIDCtl, LPCWSTR pszLabel)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->AddPushButton(dwIDCtl, pszLabel);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::AddComboBox(DWORD dwIDCtl)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->AddComboBox(dwIDCtl);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::AddRadioButtonList(DWORD dwIDCtl)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->AddRadioButtonList(dwIDCtl);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::AddCheckButton(DWORD dwIDCtl, LPCWSTR pszLabel, BOOL bChecked)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->AddCheckButton(dwIDCtl, pszLabel, bChecked);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::AddEditBox(DWORD dwIDCtl, LPCWSTR pszText)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->AddEditBox(dwIDCtl, pszText);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::AddSeparator(DWORD dwIDCtl)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->AddSeparator(dwIDCtl);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::AddText(DWORD dwIDCtl, LPCWSTR pszText)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->AddText(dwIDCtl, pszText);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::SetControlLabel(DWORD dwIDCtl, LPCWSTR pszLabel)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->SetControlLabel(dwIDCtl, pszLabel);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::GetControlState(DWORD dwIDCtl, CDCONTROLSTATEF* pdwState)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->GetControlState(dwIDCtl, pdwState);
	}
	* pdwState = CDCS_ENABLEDVISIBLE;
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::SetControlState(DWORD dwIDCtl, CDCONTROLSTATEF dwState)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->SetControlState(dwIDCtl, dwState);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::GetEditBoxText(DWORD dwIDCtl, WCHAR** ppszText)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->GetEditBoxText(dwIDCtl, ppszText);
	}
	SHStrDupW(L"", ppszText);
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::SetEditBoxText(DWORD dwIDCtl, LPCWSTR pszText)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->SetEditBoxText(dwIDCtl, pszText);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::GetCheckButtonState(DWORD dwIDCtl, BOOL* pbChecked)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->GetCheckButtonState(dwIDCtl, pbChecked);
	}
	* pbChecked = false;
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::SetCheckButtonState(DWORD dwIDCtl, BOOL bChecked)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->SetCheckButtonState(dwIDCtl, bChecked);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::AddControlItem(DWORD dwIDCtl, DWORD dwIDItem, LPCWSTR pszLabel)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->AddControlItem(dwIDCtl, dwIDItem, pszLabel);
	}
	_ctrlItems.push_back(dwIDItem);
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::RemoveControlItem(DWORD dwIDCtl, DWORD dwIDItem)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->RemoveControlItem(dwIDCtl, dwIDItem);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::RemoveAllControlItems(DWORD dwIDCtl)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->RemoveAllControlItems(dwIDCtl);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::GetControlItemState(DWORD dwIDCtl, DWORD dwIDItem, CDCONTROLSTATEF* pdwState)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->GetControlItemState(dwIDCtl, dwIDItem, pdwState);
	}
	* pdwState = CDCS_ENABLEDVISIBLE;
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::SetControlItemState(DWORD dwIDCtl, DWORD dwIDItem, CDCONTROLSTATEF dwState)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->SetControlItemState(dwIDCtl, dwIDItem, dwState);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::GetSelectedControlItem(DWORD dwIDCtl, DWORD* pdwIDItem)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->GetSelectedControlItem(dwIDCtl, pdwIDItem);
	}
	if (!_ctrlItems.empty()) {
		*pdwIDItem = _ctrlItems.back();
		return S_OK;
	}
	return E_NOTIMPL;
}

HRESULT __stdcall CFilesSaveDialog::SetSelectedControlItem(DWORD dwIDCtl, DWORD dwIDItem)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->SetSelectedControlItem(dwIDCtl, dwIDItem);
	}
	_ctrlItems.push_back(dwIDItem);
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::StartVisualGroup(DWORD dwIDCtl, LPCWSTR pszLabel)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->StartVisualGroup(dwIDCtl, pszLabel);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::EndVisualGroup(void)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->EndVisualGroup();
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::MakeProminent(DWORD dwIDCtl)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->MakeProminent(dwIDCtl);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::SetControlItemText(DWORD dwIDCtl, DWORD dwIDItem, LPCWSTR pszLabel)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->SetControlItemText(dwIDCtl, dwIDItem, pszLabel);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::Show(HWND hwndOwner)
{
	_selectedItem.clear();

	// The Files picker cannot restrict the selection to folders
	if ((_fos & FOS_PICKFOLDERS) != 0)
		return ShowSystemDialog(hwndOwner);

	// Without an output file the picker has no way to report a selection
	HANDLE closeEvent = _outputPath.empty() ? NULL : CreateEvent(NULL, FALSE, FALSE, TEXT("FILEDIALOG"));
	if (!closeEvent)
		return ShowSystemDialog(hwndOwner);

	WCHAR szBuf[MAX_PATH];
	ExpandEnvironmentStringsW(L"%LOCALAPPDATA%\\Microsoft\\WindowsApps\\files-internal.exe", szBuf, MAX_PATH - 1);

	TCHAR args[1024] = { 0 };
	PWSTR pszPath = NULL;
	if (_initFolder && SUCCEEDED(_initFolder->GetDisplayName(SIGDN_DESKTOPABSOLUTEPARSING, &pszPath)))
	{
		if (!_initName.empty())
		{
			swprintf(args, _countof(args) - 1, L"\"%s\" -directory \"%s\" -outputpath \"%s\" -select \"%s\"", szBuf, pszPath, _outputPath.c_str(), _initName.c_str());
		}
		else
		{
			swprintf(args, _countof(args) - 1, L"\"%s\" -directory \"%s\" -outputpath \"%s\"", szBuf, pszPath, _outputPath.c_str());
		}
		CoTaskMemFree(pszPath);
	}
	else
	{
		swprintf(args, _countof(args) - 1, L"\"%s\" -outputpath \"%s\"", szBuf, _outputPath.c_str());
	}

	std::wstring uriWithArgs = L"files-internal:?cmd=" + str2wstr(wstring_to_utf8_hex(args));

	SHELLEXECUTEINFO ShExecInfo = { 0 };
	ShExecInfo.cbSize = sizeof(SHELLEXECUTEINFO);
	ShExecInfo.fMask = SEE_MASK_NOCLOSEPROCESS;
	ShExecInfo.lpFile = uriWithArgs.c_str();
	ShExecInfo.nShow = SW_SHOW;

	if (!ShellExecuteEx(&ShExecInfo))
	{
		CloseHandle(closeEvent);
		return ShowSystemDialog(hwndOwner);
	}

	if (hwndOwner)
		EnableWindow(hwndOwner, FALSE);

	bool completed = WaitForPicker(closeEvent, ShExecInfo.hProcess);

	if (hwndOwner)
	{
		EnableWindow(hwndOwner, TRUE);
		SetForegroundWindow(hwndOwner);
	}

	CloseHandle(closeEvent);
	if (ShExecInfo.hProcess)
		CloseHandle(ShExecInfo.hProcess);

	// The picker never served the request, so hand it to the real dialog instead of failing the caller
	if (!completed)
		return ShowSystemDialog(hwndOwner);

	std::ifstream file(_outputPath);
	if (file.good())
	{
		std::string str;
		std::wstring_convert<std::codecvt_utf8_utf16<wchar_t>> converter;
		while (std::getline(file, str))
		{
			std::wstring wide = converter.from_bytes(str);
			_selectedItem = wide;
		}
	}
	DeleteFile(_outputPath.c_str());

	if (!_selectedItem.empty())
	{
		// Create destination file if not existing
		HANDLE hFile = CreateFile(_selectedItem.c_str(), GENERIC_WRITE, 0, 0, OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, 0);
		if (hFile != INVALID_HANDLE_VALUE)
		{
			CloseHandle(hFile);
		}
		else
		{
			_selectedItem = L"";
		}
	}
	if (!_selectedItem.empty())
	{
		if (_dialogEvents)
		{
			_dialogEvents->OnFileOk(this);
		}
	}

	return !_selectedItem.empty() ? S_OK : HRESULT_FROM_WIN32(ERROR_CANCELLED);
}

HRESULT __stdcall CFilesSaveDialog::SetFileTypes(UINT cFileTypes, const COMDLG_FILTERSPEC* rgFilterSpec)
{
	if (_systemDialog)
	{
	return _systemDialog->SetFileTypes(cFileTypes, rgFilterSpec);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::SetFileTypeIndex(UINT iFileType)
{
	if (_systemDialog)
	{
	return _systemDialog->SetFileTypeIndex(iFileType);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::GetFileTypeIndex(UINT* piFileType)
{
	if (_systemDialog)
	{
	return _systemDialog->GetFileTypeIndex(piFileType);
	}
	* piFileType = 1;
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::Advise(IFileDialogEvents* pfde, DWORD* pdwCookie)
{
	// The Files picker raises OnFileOk itself, and the real dialog needs its own sink
	_dialogEvents = pfde;
	if (_systemDialog)
	{
	return _systemDialog->Advise(pfde, pdwCookie);
	}
	*pdwCookie = 4;
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::Unadvise(DWORD dwCookie)
{
	_dialogEvents.Release();
	if (_systemDialog)
	{
	return _systemDialog->Unadvise(dwCookie);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::SetOptions(FILEOPENDIALOGOPTIONS fos)
{
	_fos = fos;
	if (_systemDialog)
	{
	return _systemDialog->SetOptions(fos);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::GetOptions(FILEOPENDIALOGOPTIONS* pfos)
{
	if (_systemDialog)
	{
	return _systemDialog->GetOptions(pfos);
	}
	* pfos = _fos;
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::SetDefaultFolder(IShellItem* psi)
{
	_initFolder = psi;
	if (_systemDialog)
	{
	return _systemDialog->SetDefaultFolder(psi);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::SetFolder(IShellItem* psi)
{
	_initFolder = psi;
	if (_systemDialog)
	{
	return _systemDialog->SetFolder(psi);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::GetFolder(IShellItem** ppsi)
{
	if (_systemDialog)
	{
	return _systemDialog->GetFolder(ppsi);
	}
	* ppsi = NULL;
	return E_NOTIMPL;
}

HRESULT __stdcall CFilesSaveDialog::GetCurrentSelection(IShellItem** ppsi)
{
	if (!_selectedItem.empty())
		return GetResult(ppsi);

	if (_systemDialog)
	{
	return _systemDialog->GetCurrentSelection(ppsi);
	}
	return GetResult(ppsi);
}

HRESULT __stdcall CFilesSaveDialog::SetFileName(LPCWSTR pszName)
{
	if (pszName)
	{
		std::wstring absPath = std::wstring(pszName);
		_initName = absPath.substr(absPath.find_last_of(L"/\\") + 1);
	}

	if (_systemDialog)
	{
	return _systemDialog->SetFileName(pszName);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::GetFileName(LPWSTR* pszName)
{
	if (!_selectedItem.empty())
		return SHStrDupW(_selectedItem.c_str(), pszName);

	if (_systemDialog)
	{
	return _systemDialog->GetFileName(pszName);
	}
	return SHStrDupW(L"", pszName);
}

HRESULT __stdcall CFilesSaveDialog::SetTitle(LPCWSTR pszTitle)
{
	if (_systemDialog)
	{
	return _systemDialog->SetTitle(pszTitle);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::SetOkButtonLabel(LPCWSTR pszText)
{
	if (_systemDialog)
	{
	return _systemDialog->SetOkButtonLabel(pszText);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::SetFileNameLabel(LPCWSTR pszLabel)
{
	if (_systemDialog)
	{
	return _systemDialog->SetFileNameLabel(pszLabel);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::GetResult(IShellItem** ppsi)
{
	*ppsi = NULL;
	if (!_selectedItem.empty())
		return SHCreateItemFromParsingName(_selectedItem.c_str(), NULL, IID_IShellItem, (void**)ppsi);

	if (_systemDialog)
	{
	return _systemDialog->GetResult(ppsi);
	}
	return E_NOTIMPL;
}

HRESULT __stdcall CFilesSaveDialog::AddPlace(IShellItem* psi, FDAP fdap)
{
	if (_systemDialog)
	{
	return _systemDialog->AddPlace(psi, fdap);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::SetDefaultExtension(LPCWSTR pszDefaultExtension)
{
	if (_systemDialog)
	{
	return _systemDialog->SetDefaultExtension(pszDefaultExtension);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::Close(HRESULT hr)
{
	if (_systemDialog)
	{
	return _systemDialog->Close(hr);
	}
	return E_NOTIMPL;
}

HRESULT __stdcall CFilesSaveDialog::SetClientGuid(REFGUID guid)
{
	if (_systemDialog)
	{
	return _systemDialog->SetClientGuid(guid);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::ClearClientData(void)
{
	if (_systemDialog)
	{
	return _systemDialog->ClearClientData();
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::SetFilter(IShellItemFilter* pFilter)
{
	if (_systemDialog)
	{
	return _systemDialog->SetFilter(pFilter);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::SetCancelButtonLabel(LPCWSTR pszLabel)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialog2>(_systemDialog)->SetCancelButtonLabel(pszLabel);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::SetNavigationRoot(IShellItem* psi)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialog2>(_systemDialog)->SetNavigationRoot(psi);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::HideControlsForHostedPickerProviderApp(void)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->HideControlsForHostedPickerProviderApp();
	}
	return E_NOTIMPL;
}

HRESULT __stdcall CFilesSaveDialog::EnableControlsForHostedPickerProviderApp(void)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->EnableControlsForHostedPickerProviderApp();
	}
	return E_NOTIMPL;
}

HRESULT __stdcall CFilesSaveDialog::GetPrivateOptions(unsigned long* pfos)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->GetPrivateOptions(pfos);
	}
	* pfos = 0;
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::SetPrivateOptions(unsigned long fos)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->SetPrivateOptions(fos);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::SetPersistenceKey(unsigned short const* pkey)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->SetPersistenceKey(pkey);
	}
	return E_NOTIMPL;
}

HRESULT __stdcall CFilesSaveDialog::HasPlaces(void)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->HasPlaces();
	}
	return E_NOTIMPL;
}

HRESULT __stdcall CFilesSaveDialog::EnumPlaces(int plc, _GUID const& riid, void** ppv)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->EnumPlaces(plc, riid, ppv);
	}
	return E_NOTIMPL;
}

HRESULT __stdcall CFilesSaveDialog::EnumControls(void** ppv)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->EnumControls(ppv);
	}
	return E_NOTIMPL;
}

HRESULT __stdcall CFilesSaveDialog::GetPersistRegkey(unsigned short** preg)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->GetPersistRegkey(preg);
	}
	return E_NOTIMPL;
}

HRESULT __stdcall CFilesSaveDialog::GetSavePropertyStore(IPropertyStore** ppstore, IPropertyDescriptionList** ppdesclist)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->GetSavePropertyStore(ppstore, ppdesclist);
	}
	return E_NOTIMPL;
}

HRESULT __stdcall CFilesSaveDialog::GetSaveExtension(unsigned short** pext)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->GetSaveExtension(pext);
	}
	return E_NOTIMPL;
}

HRESULT __stdcall CFilesSaveDialog::GetFileTypeControl(void** ftp)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->GetFileTypeControl(ftp);
	}
	return E_NOTIMPL;
}

HRESULT __stdcall CFilesSaveDialog::GetFileNameControl(void** pctrl)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->GetFileNameControl(pctrl);
	}
	return E_NOTIMPL;
}

HRESULT __stdcall CFilesSaveDialog::GetFileProtectionControl(void** pfctrl)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->GetFileProtectionControl(pfctrl);
	}
	return E_NOTIMPL;
}

HRESULT __stdcall CFilesSaveDialog::SetFolderPrivate(IShellItem* psi, int arg)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->SetFolderPrivate(psi, arg);
	}
	return E_NOTIMPL;
}

HRESULT __stdcall CFilesSaveDialog::SetCustomControlAreaHeight(unsigned int height)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->SetCustomControlAreaHeight(height);
	}
	return E_NOTIMPL;
}

HRESULT __stdcall CFilesSaveDialog::GetDialogState(unsigned long arg, unsigned long* pstate)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->GetDialogState(arg, pstate);
	}
	return E_NOTIMPL;
}

HRESULT __stdcall CFilesSaveDialog::SetAppControlsModule(void* papp)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->SetAppControlsModule(papp);
	}
	return E_NOTIMPL;
}

HRESULT __stdcall CFilesSaveDialog::SetUserEditedSaveProperties(void)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->SetUserEditedSaveProperties();
	}
	return E_NOTIMPL;
}

HRESULT __stdcall CFilesSaveDialog::ShouldShowStandardNavigationRoots(void)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->ShouldShowStandardNavigationRoots();
	}
	return E_NOTIMPL;
}

HRESULT __stdcall CFilesSaveDialog::GetNavigationRoot(_GUID const& riid, void** ppv)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->GetNavigationRoot(riid, ppv);
	}
	return E_NOTIMPL;
}

HRESULT __stdcall CFilesSaveDialog::ShouldShowFileProtectionControl(int* pfpc)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->ShouldShowFileProtectionControl(pfpc);
	}
	return E_NOTIMPL;
}

HRESULT __stdcall CFilesSaveDialog::GetCurrentDialogView(_GUID const& riid, void** ppv)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->GetCurrentDialogView(riid, ppv);
	}
	return E_NOTIMPL;
}

HRESULT __stdcall CFilesSaveDialog::SetSaveDialogEditBoxTextAndFileType(int arg, unsigned short const* pargb)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->SetSaveDialogEditBoxTextAndFileType(arg, pargb);
	}
	return E_NOTIMPL;
}

HRESULT __stdcall CFilesSaveDialog::MoveFocusFromBrowser(int arg)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->MoveFocusFromBrowser(arg);
	}
	return E_NOTIMPL;
}

HRESULT __stdcall CFilesSaveDialog::EnableOkButton(int enbl)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->EnableOkButton(enbl);
	}
	return E_NOTIMPL;
}

HRESULT __stdcall CFilesSaveDialog::InitEnterpriseId(unsigned short const* pid)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->InitEnterpriseId(pid);
	}
	return E_NOTIMPL;
}

HRESULT __stdcall CFilesSaveDialog::AdviseFirst(IFileDialogEvents* pfde, unsigned long* pdwCookie)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->AdviseFirst(pfde, pdwCookie);
	}
	return E_NOTIMPL;
}

HRESULT __stdcall CFilesSaveDialog::HandleTab(void)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->HandleTab();
	}
	return E_NOTIMPL;
}

HRESULT __stdcall CFilesSaveDialog::SetSaveAsItem(IShellItem* psi)
{
	if (psi)
	{
		_initFolder.Release();
		psi->GetParent(&_initFolder);

		PWSTR pszPath = NULL;
		if (SUCCEEDED(psi->GetDisplayName(SIGDN_NORMALDISPLAY, &pszPath)))
		{
			_initName = pszPath;
			CoTaskMemFree(pszPath);
		}
	}

	if (_systemDialog)
	{
	return _systemDialog->SetSaveAsItem(psi);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::SetProperties(IPropertyStore* pStore)
{
	if (_systemDialog)
	{
	return _systemDialog->SetProperties(pStore);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::SetCollectedProperties(IPropertyDescriptionList* pList, BOOL fAppendDefault)
{
	if (_systemDialog)
	{
	return _systemDialog->SetCollectedProperties(pList, fAppendDefault);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::GetProperties(IPropertyStore** ppStore)
{
	if (_systemDialog)
	{
	return _systemDialog->GetProperties(ppStore);
	}
	if (!_selectedItem.empty())
	{
		return SHGetPropertyStoreFromParsingName(_selectedItem.c_str(),
			NULL, GPS_DEFAULT, __uuidof(IPropertyStore), (void**)ppStore);
	}
	return E_NOTIMPL;
}

HRESULT __stdcall CFilesSaveDialog::ApplyProperties(IShellItem* psi, IPropertyStore* pStore, HWND hwnd, IFileOperationProgressSink* pSink)
{
	if (_systemDialog)
	{
	return _systemDialog->ApplyProperties(psi, pStore, hwnd, pSink);
	}
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::GetWindow(HWND* phwnd)
{
	if (_systemDialog)
	{
	return AsInterface<IOleWindow>(_systemDialog)->GetWindow(phwnd);
	}
	* phwnd = NULL;
	return S_OK;
}

HRESULT __stdcall CFilesSaveDialog::ContextSensitiveHelp(BOOL fEnterMode)
{
	if (_systemDialog)
	{
	return AsInterface<IOleWindow>(_systemDialog)->ContextSensitiveHelp(fEnterMode);
	}
	return S_OK;
}
