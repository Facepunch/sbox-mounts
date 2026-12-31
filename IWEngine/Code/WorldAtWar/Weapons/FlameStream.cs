using IWEngine.WorldAtWar.Formats;

namespace IWEngine.WorldAtWar;

/// <summary>
/// The fire that the flamethrower spits. The game has no effect for it, but builds it from a list of numbers, which are
/// the ones here.
/// </summary>
static class FlameStream
{
	public const string Effect = "waw/flame_stream", Burning = "env/fire/fx_fire_player_torso";
	const string Fire = "gfx_flamethrower_fire", Smoke = "gfx_flamethrower_smoke";
	/// <summary>How fast it leaves, in units per second, and how long it can be seen.</summary>
	const float Speed = 1000, EndSpeed = 420, Life = 0.75f;
	const float StartSize = 4, EndSize = 58;
	/// <summary>How far it burns, and how wide at its end.</summary>
	public const float Reach = 520, Width = 48;

	public static ZoneEffect Build( Func<string, ZoneMaterial> find )
	{
		if ( find( Fire ) is not { } fire ) return null;
		var flames = Element( [fire], 28, Life, Speed, EndSpeed, [(0.55f, StartSize), (0.9f, EndSize * 0.45f), (0.8f, EndSize * 0.8f), (0, EndSize)] );
		// Eight by eight little pictures, of which the first half shows one flame from start to end
		(flames.AtlasBehavior, flames.AtlasColumns, flames.AtlasRows, flames.AtlasCount, flames.AtlasLoops) = (4, 3, 3, 32, 1);
		flames.Rotation = new( -0.5f, 1 );
		flames.Gravity = new( -0.12f, -0.1f );
		var glow = Element( [], 60, 0.09f, Speed, EndSpeed, [(1, 260), (1, 200)] );
		glow.Shape = EffectShape.OmniLight;
		foreach ( var (look, width) in glow.Looks )
			foreach ( var color in new[] { look.Color, width.Color } ) (color[0], color[1], color[2]) = (0.7f, 0.4f, 0.08f);
		var elements = new List<ZoneEffectElement> { flames, glow };
		if ( find( Smoke ) is { } smoke )
		{
			var puffs = Element( [smoke], 130, 1.3f, Speed * 0.5f, 60, [(0, 20), (0, 40), (0.2f, 70), (0, 100)] );
			(puffs.AtlasBehavior, puffs.AtlasColumns, puffs.AtlasRows, puffs.AtlasCount, puffs.AtlasLoops) = (4, 3, 3, 64, 1);
			puffs.Rotation = new( 0, MathF.Tau );
			puffs.Gravity = new( -0.2f, -0.08f );
			elements.Add( puffs );
		}
		return new() { Name = Effect, Looping = elements.Count, Elements = elements.ToArray() };
	}

	static ZoneEffectElement Element( ZoneMaterial[] materials, int every, float life, float from, float to, (float Alpha, float Size)[] steps )
	{
		static EffectRange[] none() => [default, default, default];
		// In units per millisecond, and how far it gets of what it would at one of those
		EffectMotion motion( float speed, float way ) => new( [speed / 1000, -0.02f, -0.02f], [0, 0.04f, 0.04f], [way / 1000, 0, 0], [0, 0, 0] );
		(EffectLook, EffectLook) look( float alpha, float size ) => (new( [1, 1, 1, alpha], 0, 0, size, size, 1 ), new( [1, 1, 1, alpha], 0, 0, size * 0.2f, size * 0.2f, 0 ));
		return new()
		{
			Shape = EffectShape.Billboard,
			Flags = EffectFlags.SpawnRelative | EffectFlags.RunRelativeToSpawn | EffectFlags.Collides | EffectFlags.DiesOnTouch | EffectFlags.HasGravity,
			SpawnA = every,
			SpawnB = int.MaxValue,
			Life = new( life * 0.85f, life * 0.3f ),
			Origin = none(),
			Angles = none(),
			Spin = none(),
			LocalMotion = [motion( from, 0 ), motion( to, (from + to) / 2 )],
			Looks = steps.Select( x => look( x.Alpha, x.Size ) ).ToArray(),
			Materials = materials
		};
	}
}
