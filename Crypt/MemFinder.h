#pragma pack(1)
#pragma once

#include <vector>
using std::vector;

class MemFinder
{
public:
	// The base address all clients are linked at. Newer clients support ASLR, so they are rarely loaded there.
	static const DWORD PREFERRED_BASE = 0x00400000;

	// Converts an address in a client loaded at PREFERRED_BASE to where it really is in this process
	static DWORD FromPreferred( DWORD address );

	// True if the client supports ASLR (the SDL based clients, 7.0.119 and up)
	static bool IsRelocatable();

	// hint and addressMax are real addresses, the hints for AddEntry are relative to PREFERRED_BASE
	static DWORD Find( const void *data, int length, DWORD hint = 0, DWORD addressMax = 0xFFFFFFFF );

	MemFinder();
	~MemFinder();

	void AddEntry( const void *data, int length, unsigned int maxResults, DWORD hint );
	void AddEntry( const void *data, int length, DWORD hint = 0x00400000 ) { AddEntry( data, length, 1, hint ); }

	DWORD GetAddress( const void *data, int length, unsigned int idx = 0 );

	void Execute();

	void Clear();

private:
	struct Entry
	{
		char *Data;
		int Length;
		DWORD PositionHint;
		unsigned int MaxResults;
		vector<DWORD> Results;
	};

	vector<Entry> _Entries;
	bool _Executed;
};
