using System;

namespace SithEngine;

public sealed class SithAmmoLoader( string title, int maxReserve ) : ResourceLoader<SithMount>
{
	protected override object Load() => new BaseAmmoResource { Title = title, MaxReserve = maxReserve };
}
