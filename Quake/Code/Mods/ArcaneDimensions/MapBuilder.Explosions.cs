namespace Quake;

partial class MapBuilder
{
	private void AddArcaneExplosion( GameObject world, BSP.Entity entity )
	{
		if ( string.IsNullOrEmpty( entity.TargetName ) ) return;
		var go = new GameObject( world, true, entity.TargetName ) { WorldTransform = entity.Transform, NetworkMode = NetworkMode.Object };
		var effect = go.AddComponent<Mods.ArcaneDimensions.Explosion>();
		effect.Delay = entity.GetFloat( "delay" );
		effect.Once = entity.GetFloat( "wait" ) <= 0;
		int flags = entity.SpawnFlags;
		if ( (flags & 4) != 0 )
		{
			effect.Dust = true;
			effect.DustModel = Host.AssetPath( PakDir, "progs/proj_smoke.mdl", "vmdl" );
			effect.Count = entity.GetInt( "count" );
			var basis = new Vector3( 100, 25, 100 );
			var speed = entity.GetVector( "pos1" );
			var variation = entity.GetVector( "pos2" );
			effect.Speed = speed == Vector3.Zero ? basis : speed;
			effect.Variation = variation == Vector3.Zero ? basis : variation;
		}
		else
		{
			int style = entity.GetInt( "style" );
			if ( style is < 0 or > 4 ) style = 0;
			effect.Style = style;
			string[] sprites = style switch
			{
				1 => ["s_exp_plasma_small", "s_exp_plasma_big", "s_exp_plasma_big"],
				2 => ["s_exp_poison_small", "s_exp_poison_med", "s_exp_poison_med"],
				3 => ["s_exp_electric", "s_exp_electric", "s_exp_electric"],
				4 => ["s_burst_smoke", "s_burst_flame", "s_burst_poison"],
				_ => ["s_exp_small", "s_exp_med", "s_exp_big"]
			};
			effect.Sprites = sprites.Select( name => Host.AssetPath( PakDir, $"progs/{name}.spr", "sprite" ) ).ToArray();
			int height = entity.GetInt( "height" );
			effect.Size = height is -1 or 2 or 3 ? height : 1;
			// The shipped progs replace every nonnegative dmg with 40.
			effect.Damage = entity.GetFloat( "dmg" ) >= 0 ? 40 : 0;
			effect.Particles = (flags & 2) == 0 && style == 0;
			if ( (flags & 2) == 0 && style is 1 or 2 )
				effect.Colors = PaletteBurst.Colors( Host.GetPalette( PakDir ), style == 1 ? 39 : 55, 8 );
			string sound = entity.GetString( "noise" ) ?? (style switch
			{
				3 => "weapons/plasma_hit.wav",
				4 => "weapons/resist_rocket.wav",
				_ => "weapons/r_exp3b.wav"
			});
			effect.Sound = Host.AssetPath( PakDir, $"sound/{sound}", "vsnd" );
		}

		RegisterInput( entity.TargetName, effect, nameof( effect.Activate ) );
		RegisterRemoval( entity.TargetName, effect );
	}
}
