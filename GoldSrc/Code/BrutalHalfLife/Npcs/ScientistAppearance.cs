using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Hide]
public sealed class ScientistAppearance : Component
{
	ScientistBase _npc;
	TimeUntil _nextBlink;
	TimeUntil _blinkEnds;
	bool _dazzled;
	string _openSkin;

	[Sync( SyncFlags.FromHost ), Change( nameof( BlinkSkinChanged ) )]
	int BlinkSkin { get; set; } = -1;

	internal static int Family( ScientistBase npc ) => npc.Body is >= 0 and <= 3 ? npc.Body : npc.GameObject.Id.GetHashCode() & 3;
	internal static int Head( ScientistBase npc ) => Family( npc ) switch { 1 => 4, 2 => 7, 3 => 10, _ => 0 };

	internal static void Apply( ScientistBase npc, bool holdingNeedle )
	{
		npc.Renderer.SetBodyGroup( "needle", holdingNeedle ? 0 : 1 );
		var keepGlasses = Family( npc ) == 0 && (npc.PreDisaster || ((uint)npc.GameObject.Id.GetHashCode() >> 2 & 3) != 0);
		npc.Renderer.SetBodyGroup( "glasses", keepGlasses ? 0 : 1 );

		if ( npc.GetComponent<ScientistAppearance>( true ) is { } appearance )
		{
			appearance._npc = npc;
			if ( appearance.BlinkSkin >= 0 ) appearance.BlinkSkinChanged( -1, appearance.BlinkSkin );
		}
	}

	protected override void OnStart()
	{
		if ( Networking.IsHost ) _nextBlink = Game.Random.Float( 2, 8 );
	}

	internal void Dazzle() => _dazzled = true;

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || _npc is not { Health: > 0 } || _npc.Renderer?.Animation.IsValid != true ) return;

		if ( BlinkSkin >= 0 && _blinkEnds <= 0 )
		{
			BlinkSkin = -1;
			_dazzled = false;
		}
		else if ( BlinkSkin < 0 && (_dazzled || _nextBlink <= 0) && ClosedSkin() is { } closed )
		{
			BlinkSkin = closed;
			_blinkEnds = _dazzled ? Game.Random.Float( 0.7f, 2.5f ) : Game.Random.Float( 0.07f, 0.14f );
			_nextBlink = Game.Random.Float( 2, 8 );
		}
	}

	int? ClosedSkin()
	{
		var current = _npc.Renderer.MaterialGroup;
		return current switch
		{
			null or "" or "default" or "Skin 0" => 7,
			"Skin 1" => 8,
			"Skin 2" => 9,
			"Skin 4" => 10,
			"Skin 5" => 11,
			"Skin 6" => 12,
			"Skin 13" => 19,
			"Skin 14" => 20,
			"Skin 15" => 21,
			"Skin 16" => 22,
			"Skin 17" => 23,
			"Skin 18" => 24,
			_ => null
		};
	}

	void BlinkSkinChanged( int before, int after )
	{
		if ( _npc?.Renderer.IsValid() != true || !_npc.Renderer.Model.IsValid() ) return;
		if ( after >= 0 )
		{
			if ( _npc.Renderer.MaterialGroup == $"Skin {after}" ) return;
			_openSkin = _npc.Renderer.MaterialGroup;
			_npc.Renderer.MaterialGroup = $"Skin {after}";
		}
		else if ( _npc.Renderer.MaterialGroup == $"Skin {before}" )
			_npc.Renderer.MaterialGroup = _openSkin;
	}
}
