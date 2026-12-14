// x64 shell entry point. Keep the CLR, the archive parser and all image processing
// out of the caller. COM marshals the factory and handler to the local server.
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <guiddef.h>
#include <string.h>

__declspec(dllimport) HRESULT WINAPI CoGetClassObject(const GUID *, DWORD, void *, const GUID *, void **);
static const GUID thumbnail = {0x2318bad5,0x9332,0x4a66,{0x89,0xc9,0x01,0xe6,0xc6,0x71,0xa6,0x50}};
static const GUID preview = {0x3654a7ac,0x5304,0x4dcc,{0xb3,0x30,0xd6,0x78,0x71,0x40,0xb9,0x78}};
static const GUID backend = {0xe650586e,0x51ce,0x4301,{0x87,0x44,0xe7,0x86,0x47,0xf0,0xf9,0x05}};

__declspec(dllexport) HRESULT WINAPI DllGetClassObject(const GUID *cls, const GUID *iid, void **out)
{
    *out = NULL;
    if (memcmp(cls, &thumbnail, sizeof(GUID)) && memcmp(cls, &preview, sizeof(GUID)))
        return (HRESULT)0x80040111;
    return CoGetClassObject(&backend, 4 /* CLSCTX_LOCAL_SERVER */, NULL, iid, out);
}

__declspec(dllexport) HRESULT WINAPI DllCanUnloadNow(void) { return 0; }
