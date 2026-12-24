#include "stdafx.h"
#include "MemFinder.h"

static IMAGE_NT_HEADERS32 *GetClientHeaders()
{
	BYTE *base = (BYTE*)GetModuleHandle(NULL);
	return (IMAGE_NT_HEADERS32*)(base + ((IMAGE_DOS_HEADER*)base)->e_lfanew);
}

DWORD MemFinder::FromPreferred(DWORD address)
{
	return (DWORD)GetModuleHandle(NULL) + (address - PREFERRED_BASE);
}

bool MemFinder::IsRelocatable()
{
	return (GetClientHeaders()->OptionalHeader.DllCharacteristics & IMAGE_DLLCHARACTERISTICS_DYNAMIC_BASE) != 0;
}

// Only the parts of the client's own image that are backed by the exe file are searched. Everything we look
// for is code or initialized data, and the SDL client has almost 90MB of zeroed data that isn't worth reading.
DWORD MemFinder::Find(const void *data, int length, DWORD addressHint, DWORD addressMax)
{
	DWORD base = (DWORD)GetModuleHandle(NULL);
	IMAGE_NT_HEADERS32 *headers = GetClientHeaders();
	IMAGE_SECTION_HEADER *section = IMAGE_FIRST_SECTION(headers);
	const BYTE first = *(const BYTE*)data;

	for (int i = 0; i < headers->FileHeader.NumberOfSections; i++, section++)
	{
		DWORD start = base + section->VirtualAddress;
		DWORD end = start + min(section->SizeOfRawData, section->Misc.VirtualSize);

		if (start < addressHint)
			start = addressHint;
		if (end > addressMax)
			end = addressMax;

		if (start >= end || end - start < (DWORD)length || IsBadReadPtr((void*)start, end - start))
			continue;

		const DWORD last = end - length;
		while (start <= last)
		{
			const void *match = memchr((const void*)start, first, last - start + 1);
			if (!match)
				break;

			if (memcmp(match, data, length) == 0)
				return (DWORD)match;

			start = (DWORD)match + 1;
		}
	}

	return 0;
}

MemFinder::MemFinder()
{
	Clear();
}

MemFinder::~MemFinder()
{
	Clear();
}

void MemFinder::Clear()
{
	_Executed = false;

	for (unsigned int i = 0; i<_Entries.size(); i++)
		delete[] _Entries[i].Data;

	_Entries.clear();
}


void MemFinder::AddEntry(const void *data, int length, unsigned int maxResults, DWORD hint)
{
	Entry ent;

	ent.Data = new char[length];
	memcpy(ent.Data, data, length);

	ent.Length = length;
	ent.MaxResults = maxResults;
	ent.PositionHint = hint;

	_Entries.push_back(ent);
}

DWORD MemFinder::GetAddress(const void *data, int length, unsigned int idx)
{
	if (!_Executed)
		return 0;

	for (unsigned int i = 0; i < _Entries.size(); i++)
	{
		if (_Entries[i].Length != length)
			continue;

		if (!memcmp(data, _Entries[i].Data, length))
		{
			if (idx < _Entries[i].Results.size())
				return _Entries[i].Results[idx];
			else
				return 0;
		}
	}

	return 0;
}

void MemFinder::Execute()
{
	for (unsigned int i = 0; i < _Entries.size(); i++)
	{
		Entry &e = _Entries[i];
		DWORD pos = FromPreferred(e.PositionHint);

		while (e.Results.size() < e.MaxResults)
		{
			pos = Find(e.Data, e.Length, pos);
			if (!pos)
				break;

			e.Results.push_back(pos);
			pos++;
		}
	}

	_Executed = true;
}

