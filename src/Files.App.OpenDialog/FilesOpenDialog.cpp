// Copyright (c) Files Community
// Licensed under the MIT License.

// Abstract:
//  Implementation of CFilesOpenDialog.

#include "pch.h"
#include <shlobj.h>
#include <iostream>
#include <fstream>
#include <cstdio>
#include <locale>
#include <codecvt>
#include "FilesOpenDialog.h"

CComPtr<IFileOpenDialog> GetSystemDialog()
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
	if (FAILED(dllGetClassObject(CLSID_FileOpenDialog, IID_IClassFactory, (void**)&pClassFactory)) || !pClassFactory)
		return nullptr;

	CComPtr<IFileOpenDialog> systemDialog;
	if (FAILED(pClassFactory->CreateInstance(NULL, IID_IFileOpenDialog, (void**)&systemDialog)))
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
CComPtr<T> AsInterface(CComPtr<IFileOpenDialog> dialog)
{
	CComPtr<T> dialogInterface;
	dialog->QueryInterface<T>(&dialogInterface);

	return dialogInterface;
}

CFilesOpenDialog::CFilesOpenDialog()
{
	_fos = FOS_FILEMUSTEXIST | FOS_PATHMUSTEXIST;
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

HRESULT CFilesOpenDialog::ShowSystemDialog(HWND hwndOwner)
{
	if (!_systemDialog)
		return HRESULT_FROM_WIN32(ERROR_CANCELLED);

	return _systemDialog->Show(hwndOwner);
}

void CFilesOpenDialog::FinalRelease()
{
	_systemDialog.Release();
	_initFolder.Release();
	_dialogEvents.Release();
	DeleteFile(_outputPath.c_str());
}

STDAPICALL CFilesOpenDialog::Show(HWND hwndOwner)
{
	_selectedItems.clear();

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
		swprintf(args, _countof(args) - 1, L"\"%s\" -directory \"%s\" -outputpath \"%s\"", szBuf, pszPath, _outputPath.c_str());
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
			_selectedItems.push_back(wide);
		}
	}

	DeleteFile(_outputPath.c_str());

	if (!_selectedItems.empty())
	{
		if (_dialogEvents)
			_dialogEvents->OnFileOk(this);
	}

	return !_selectedItems.empty() ? S_OK : HRESULT_FROM_WIN32(ERROR_CANCELLED);
}

STDAPICALL CFilesOpenDialog::SetFileTypes(UINT cFileTypes, const COMDLG_FILTERSPEC* rgFilterSpec)
{
	if (_systemDialog)
	{
	return _systemDialog->SetFileTypes(cFileTypes, rgFilterSpec);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::SetFileTypeIndex(UINT iFileType)
{
	if (_systemDialog)
	{
	return _systemDialog->SetFileTypeIndex(iFileType);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::GetFileTypeIndex(UINT* piFileType)
{
	if (_systemDialog)
	{
	return _systemDialog->GetFileTypeIndex(piFileType);
	}
	* piFileType = 1;
	return S_OK;
}

STDAPICALL CFilesOpenDialog::Advise(IFileDialogEvents* pfde, DWORD* pdwCookie)
{
	// The Files picker raises OnFileOk itself, and the real dialog needs its own sink
	_dialogEvents = pfde;
	if (_systemDialog)
	{
	return _systemDialog->Advise(pfde, pdwCookie);
	}
	*pdwCookie = 1;
	return S_OK;
}

STDAPICALL CFilesOpenDialog::Unadvise(DWORD dwCookie)
{
	_dialogEvents.Release();
	if (_systemDialog)
	{
	return _systemDialog->Unadvise(dwCookie);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::SetOptions(FILEOPENDIALOGOPTIONS fos)
{
	_fos = fos;
	if (_systemDialog)
	{
	return _systemDialog->SetOptions(fos);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::GetOptions(FILEOPENDIALOGOPTIONS* pfos)
{
	if (_systemDialog)
	{
	return _systemDialog->GetOptions(pfos);
	}
	* pfos = _fos;
	return S_OK;
}

STDAPICALL CFilesOpenDialog::SetDefaultFolder(IShellItem* psi)
{
	_initFolder = psi;
	if (_systemDialog)
	{
	return _systemDialog->SetDefaultFolder(psi);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::SetFolder(IShellItem* psi)
{
	_initFolder = psi;
	if (_systemDialog)
	{
	return _systemDialog->SetFolder(psi);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::GetFolder(IShellItem** ppsi)
{
	if (_systemDialog)
	{
	return _systemDialog->GetFolder(ppsi);
	}
	* ppsi = NULL;
	return E_NOTIMPL;
}

STDAPICALL CFilesOpenDialog::GetCurrentSelection(IShellItem** ppsi)
{
	if (!_selectedItems.empty())
		return GetResult(ppsi);

	if (_systemDialog)
	{
	return _systemDialog->GetCurrentSelection(ppsi);
	}
	return GetResult(ppsi);
}

STDAPICALL CFilesOpenDialog::SetFileName(LPCWSTR pszName)
{
	if (_systemDialog)
	{
	return _systemDialog->SetFileName(pszName);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::GetFileName(LPWSTR* pszName)
{
	if (!_selectedItems.empty())
		return SHStrDupW(_selectedItems[0].c_str(), pszName);

	if (_systemDialog)
	{
	return _systemDialog->GetFileName(pszName);
	}
	return SHStrDupW(L"", pszName);
}

STDAPICALL CFilesOpenDialog::SetTitle(LPCWSTR pszTitle)
{
	if (_systemDialog)
	{
	return _systemDialog->SetTitle(pszTitle);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::SetOkButtonLabel(LPCWSTR pszText)
{
	if (_systemDialog)
	{
	return _systemDialog->SetOkButtonLabel(pszText);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::SetFileNameLabel(LPCWSTR pszLabel)
{
	if (_systemDialog)
	{
	return _systemDialog->SetFileNameLabel(pszLabel);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::GetResult(IShellItem** ppsi)
{
	*ppsi = NULL;
	if (!_selectedItems.empty())
		return SHCreateItemFromParsingName(_selectedItems[0].c_str(), NULL, IID_IShellItem, (void**)ppsi);

	if (_systemDialog)
	{
	return _systemDialog->GetResult(ppsi);
	}
	return E_NOTIMPL;
}

STDAPICALL CFilesOpenDialog::AddPlace(IShellItem* psi, FDAP fdap)
{
	if (_systemDialog)
	{
	return _systemDialog->AddPlace(psi, fdap);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::SetDefaultExtension(LPCWSTR pszDefaultExtension)
{
	if (_systemDialog)
	{
	return _systemDialog->SetDefaultExtension(pszDefaultExtension);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::Close(HRESULT hr)
{
	if (_systemDialog)
	{
	return _systemDialog->Close(hr);
	}
	return E_NOTIMPL;
}

STDAPICALL CFilesOpenDialog::SetClientGuid(REFGUID guid)
{
	if (_systemDialog)
	{
	return _systemDialog->SetClientGuid(guid);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::ClearClientData(void)
{
	if (_systemDialog)
	{
	return _systemDialog->ClearClientData();
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::SetFilter(IShellItemFilter* pFilter)
{
	if (_systemDialog)
	{
	return _systemDialog->SetFilter(pFilter);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::GetResults(IShellItemArray** ppenum)
{
	*ppenum = NULL;
	if (!_selectedItems.empty())
	{
		std::vector<PIDLIST_ABSOLUTE> pidls;
		for (const std::wstring& ipath : _selectedItems)
		{
			CComPtr<IShellItem> psi;
			if (SUCCEEDED(SHCreateItemFromParsingName(ipath.c_str(), NULL, IID_PPV_ARGS(&psi))))
			{
				PIDLIST_ABSOLUTE pidl = NULL;
				if (SUCCEEDED(SHGetIDListFromObject(psi, &pidl)))
					pidls.push_back(pidl);
			}
		}

		if (pidls.empty())
			return E_FAIL;

		HRESULT hr = SHCreateShellItemArrayFromIDLists((UINT)pidls.size(), (LPCITEMIDLIST*)pidls.data(), ppenum);
		for (PIDLIST_ABSOLUTE item : pidls)
		{
			CoTaskMemFree(item);
		}
		return hr;
	}

	if (_systemDialog)
	{
	return _systemDialog->GetResults(ppenum);
	}
	return E_NOTIMPL;
}

STDAPICALL CFilesOpenDialog::GetSelectedItems(IShellItemArray** ppsai)
{
	if (!_selectedItems.empty())
		return GetResults(ppsai);

	if (_systemDialog)
	{
	return _systemDialog->GetSelectedItems(ppsai);
	}
	return GetResults(ppsai);
}

STDAPICALL CFilesOpenDialog::EnableOpenDropDown(DWORD dwIDCtl)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->EnableOpenDropDown(dwIDCtl);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::AddMenu(DWORD dwIDCtl, LPCWSTR pszLabel)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->AddMenu(dwIDCtl, pszLabel);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::AddPushButton(DWORD dwIDCtl, LPCWSTR pszLabel)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->AddPushButton(dwIDCtl, pszLabel);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::AddComboBox(DWORD dwIDCtl)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->AddComboBox(dwIDCtl);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::AddRadioButtonList(DWORD dwIDCtl)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->AddRadioButtonList(dwIDCtl);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::AddCheckButton(DWORD dwIDCtl, LPCWSTR pszLabel, BOOL bChecked)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->AddCheckButton(dwIDCtl, pszLabel, bChecked);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::AddEditBox(DWORD dwIDCtl, LPCWSTR pszText)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->AddEditBox(dwIDCtl, pszText);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::AddSeparator(DWORD dwIDCtl)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->AddSeparator(dwIDCtl);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::AddText(DWORD dwIDCtl, LPCWSTR pszText)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->AddText(dwIDCtl, pszText);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::SetControlLabel(DWORD dwIDCtl, LPCWSTR pszLabel)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->SetControlLabel(dwIDCtl, pszLabel);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::GetControlState(DWORD dwIDCtl, CDCONTROLSTATEF* pdwState)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->GetControlState(dwIDCtl, pdwState);
	}
	* pdwState = CDCS_ENABLEDVISIBLE;
	return S_OK;
}

STDAPICALL CFilesOpenDialog::SetControlState(DWORD dwIDCtl, CDCONTROLSTATEF dwState)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->SetControlState(dwIDCtl, dwState);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::GetEditBoxText(DWORD dwIDCtl, WCHAR** ppszText)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->GetEditBoxText(dwIDCtl, ppszText);
	}
	SHStrDupW(L"", ppszText);
	return S_OK;
}

STDAPICALL CFilesOpenDialog::SetEditBoxText(DWORD dwIDCtl, LPCWSTR pszText)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->SetEditBoxText(dwIDCtl, pszText);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::GetCheckButtonState(DWORD dwIDCtl, BOOL* pbChecked)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->GetCheckButtonState(dwIDCtl, pbChecked);
	}
	* pbChecked = false;
	return S_OK;
}

STDAPICALL CFilesOpenDialog::SetCheckButtonState(DWORD dwIDCtl, BOOL bChecked)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->SetCheckButtonState(dwIDCtl, bChecked);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::AddControlItem(DWORD dwIDCtl, DWORD dwIDItem, LPCWSTR pszLabel)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->AddControlItem(dwIDCtl, dwIDItem, pszLabel);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::RemoveControlItem(DWORD dwIDCtl, DWORD dwIDItem)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->RemoveControlItem(dwIDCtl, dwIDItem);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::RemoveAllControlItems(DWORD dwIDCtl)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->RemoveAllControlItems(dwIDCtl);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::GetControlItemState(DWORD dwIDCtl, DWORD dwIDItem, CDCONTROLSTATEF* pdwState)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->GetControlItemState(dwIDCtl, dwIDItem, pdwState);
	}
	* pdwState = CDCS_ENABLEDVISIBLE;
	return S_OK;
}

STDAPICALL CFilesOpenDialog::SetControlItemState(DWORD dwIDCtl, DWORD dwIDItem, CDCONTROLSTATEF dwState)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->SetControlItemState(dwIDCtl, dwIDItem, dwState);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::GetSelectedControlItem(DWORD dwIDCtl, DWORD* pdwIDItem)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->GetSelectedControlItem(dwIDCtl, pdwIDItem);
	}
	* pdwIDItem = 0;
	return S_OK;
}

STDAPICALL CFilesOpenDialog::SetSelectedControlItem(DWORD dwIDCtl, DWORD dwIDItem)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->SetSelectedControlItem(dwIDCtl, dwIDItem);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::StartVisualGroup(DWORD dwIDCtl, LPCWSTR pszLabel)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->StartVisualGroup(dwIDCtl, pszLabel);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::EndVisualGroup(void)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->EndVisualGroup();
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::MakeProminent(DWORD dwIDCtl)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->MakeProminent(dwIDCtl);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::SetControlItemText(DWORD dwIDCtl, DWORD dwIDItem, LPCWSTR pszLabel)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogCustomize>(_systemDialog)->SetControlItemText(dwIDCtl, dwIDItem, pszLabel);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::SetCancelButtonLabel(LPCWSTR pszLabel)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialog2>(_systemDialog)->SetCancelButtonLabel(pszLabel);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::SetNavigationRoot(IShellItem* psi)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialog2>(_systemDialog)->SetNavigationRoot(psi);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::SetSite(IUnknown* pUnkSite)
{
	if (_systemDialog)
	{
	return AsInterface<IObjectWithSite>(_systemDialog)->SetSite(pUnkSite);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::GetSite(REFIID riid, void** ppvSite)
{
	if (_systemDialog)
	{
	return AsInterface<IObjectWithSite>(_systemDialog)->GetSite(riid, ppvSite);
	}
	return E_NOTIMPL;
}

STDAPICALL CFilesOpenDialog::HideControlsForHostedPickerProviderApp(void)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->HideControlsForHostedPickerProviderApp();
	}
	return E_NOTIMPL;
}

STDAPICALL CFilesOpenDialog::EnableControlsForHostedPickerProviderApp(void)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->EnableControlsForHostedPickerProviderApp();
	}
	return E_NOTIMPL;
}

STDAPICALL CFilesOpenDialog::GetPrivateOptions(unsigned long* pfos)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->GetPrivateOptions(pfos);
	}
	* pfos = 0;
	return S_OK;
}

STDAPICALL CFilesOpenDialog::SetPrivateOptions(unsigned long fos)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->SetPrivateOptions(fos);
	}
	return S_OK;
}

STDAPICALL CFilesOpenDialog::SetPersistenceKey(unsigned short const* pkey)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->SetPersistenceKey(pkey);
	}
	return E_NOTIMPL;
}

STDAPICALL CFilesOpenDialog::HasPlaces(void)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->HasPlaces();
	}
	return E_NOTIMPL;
}

STDAPICALL CFilesOpenDialog::EnumPlaces(int plc, _GUID const& riid, void** ppv)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->EnumPlaces(plc, riid, ppv);
	}
	return E_NOTIMPL;
}

STDAPICALL CFilesOpenDialog::EnumControls(void** ppv)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->EnumControls(ppv);
	}
	return E_NOTIMPL;
}

STDAPICALL CFilesOpenDialog::GetPersistRegkey(unsigned short** preg)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->GetPersistRegkey(preg);
	}
	return E_NOTIMPL;
}

STDAPICALL CFilesOpenDialog::GetSavePropertyStore(IPropertyStore** ppstore, IPropertyDescriptionList** ppdesclist)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->GetSavePropertyStore(ppstore, ppdesclist);
	}
	return E_NOTIMPL;
}

STDAPICALL CFilesOpenDialog::GetSaveExtension(unsigned short** pext)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->GetSaveExtension(pext);
	}
	return E_NOTIMPL;
}

STDAPICALL CFilesOpenDialog::GetFileTypeControl(void** ftp)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->GetFileTypeControl(ftp);
	}
	return E_NOTIMPL;
}

STDAPICALL CFilesOpenDialog::GetFileNameControl(void** pctrl)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->GetFileNameControl(pctrl);
	}
	return E_NOTIMPL;
}

STDAPICALL CFilesOpenDialog::GetFileProtectionControl(void** pfctrl)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->GetFileProtectionControl(pfctrl);
	}
	return E_NOTIMPL;
}

STDAPICALL CFilesOpenDialog::SetFolderPrivate(IShellItem* psi, int arg)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->SetFolderPrivate(psi, arg);
	}
	return E_NOTIMPL;
}

STDAPICALL CFilesOpenDialog::SetCustomControlAreaHeight(unsigned int height)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->SetCustomControlAreaHeight(height);
	}
	return E_NOTIMPL;
}

STDAPICALL CFilesOpenDialog::GetDialogState(unsigned long arg, unsigned long* pstate)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->GetDialogState(arg, pstate);
	}
	return E_NOTIMPL;
}

STDAPICALL CFilesOpenDialog::SetAppControlsModule(void* papp)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->SetAppControlsModule(papp);
	}
	return E_NOTIMPL;
}

STDAPICALL CFilesOpenDialog::SetUserEditedSaveProperties(void)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->SetUserEditedSaveProperties();
	}
	return E_NOTIMPL;
}

STDAPICALL CFilesOpenDialog::ShouldShowStandardNavigationRoots(void)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->ShouldShowStandardNavigationRoots();
	}
	return E_NOTIMPL;
}

STDAPICALL CFilesOpenDialog::GetNavigationRoot(_GUID const& riid, void** ppv)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->GetNavigationRoot(riid, ppv);
	}
	return E_NOTIMPL;
}

STDAPICALL CFilesOpenDialog::ShouldShowFileProtectionControl(int* pfpc)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->ShouldShowFileProtectionControl(pfpc);
	}
	return E_NOTIMPL;
}

STDAPICALL CFilesOpenDialog::GetCurrentDialogView(_GUID const& riid, void** ppv)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->GetCurrentDialogView(riid, ppv);
	}
	return E_NOTIMPL;
}

STDAPICALL CFilesOpenDialog::SetSaveDialogEditBoxTextAndFileType(int arg, unsigned short const* pargb)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->SetSaveDialogEditBoxTextAndFileType(arg, pargb);
	}
	return E_NOTIMPL;
}

STDAPICALL CFilesOpenDialog::MoveFocusFromBrowser(int arg)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->MoveFocusFromBrowser(arg);
	}
	return E_NOTIMPL;
}

STDAPICALL CFilesOpenDialog::EnableOkButton(int enbl)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->EnableOkButton(enbl);
	}
	return E_NOTIMPL;
}

STDAPICALL CFilesOpenDialog::InitEnterpriseId(unsigned short const* pid)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->InitEnterpriseId(pid);
	}
	return E_NOTIMPL;
}

STDAPICALL CFilesOpenDialog::AdviseFirst(IFileDialogEvents* pfde, unsigned long* pdwCookie)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->AdviseFirst(pfde, pdwCookie);
	}
	return E_NOTIMPL;
}

STDAPICALL CFilesOpenDialog::HandleTab(void)
{
	if (_systemDialog)
	{
	return AsInterface<IFileDialogPrivate>(_systemDialog)->HandleTab();
	}
	return E_NOTIMPL;
}
