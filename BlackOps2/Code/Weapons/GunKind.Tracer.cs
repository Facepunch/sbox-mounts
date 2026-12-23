using BlackOps2.Formats;

namespace BlackOps2;

sealed partial class GunKind
{
	/// <summary>The one look that the game has for the bullets of an upgraded gun. Only its MG08 uses it, here all of them do.</summary>
	const string UpgradedTracer = "lmg_ug";
	/// <summary>Brightens smoke that takes on a color.</summary>
	const float SmokeTint = 1.8f;

	ZoneTracer _tracer;
	bool _tracerKnown;

	/// <summary>The streak of its bullets, or null when they have none.</summary>
	public ZoneTracer Tracer
	{
		get
		{
			if ( !_tracerKnown ) _tracer = FindTracer();
			_tracerKnown = true;
			return _tracer;
		}
	}

	ZoneTracer FindTracer()
	{
		if ( Launches || Weapon.Tracer is not { } own ) return null;
		// Some only name one from another file
		own = own.Material is null ? Named( own.Name.TrimStart( ',' ) ) : own;
		if ( own is null || !Upgraded || Named( UpgradedTracer ) is not { } upgraded || own == upgraded ) return own;
		if ( own.Type == upgraded.Type ) return own with { Every = upgraded.Every, Width = own.Width * 2, Colors = upgraded.Colors };
		var tint = upgraded.Colors[^1];
		return own with { Colors = own.Colors.Select( x => (x.R * tint.R * SmokeTint, x.G * tint.G * SmokeTint, x.B * tint.B * SmokeTint, x.A) ).ToArray() };
	}

	ZoneTracer Named( string name ) => _host.Guns.Select( x => x.Weapon.Tracer ).FirstOrDefault( x => x?.Material is not null && x.Name == name );
}
