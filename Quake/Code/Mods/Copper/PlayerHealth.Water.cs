namespace Quake.Mods.Copper;

public sealed partial class PlayerHealth
{
	private float airUntil;
	private TimeUntil nextDrown, nextBurn;
	private LiquidMap.Liquid previousLiquid = LiquidMap.Liquid.Dry;

	private void UpdateWater( LiquidMap map )
	{
		var origin = player.WorldPosition;
		if ( player.Body.IsValid() && player.Body.Tags.Has( "noclip" ) )
		{
			airUntil = Time.Now + 120;
			submerged = false;
			return;
		}

		var (depth, kind) = SampleWater( map, origin, player.CurrentHeight );
		if ( previousLiquid == LiquidMap.Liquid.Dry && depth > 0 )
		{
			var sound = kind switch { LiquidMap.Liquid.Lava => map.EnterLava, LiquidMap.Liquid.Slime => map.EnterSlime, _ => map.EnterWater };
			if ( sound is not null ) MapAudio.Play( sound, origin );
			nextBurn = 0;
		}
		else if ( depth == 0 && previousLiquid != LiquidMap.Liquid.Dry && map.LeaveWater is not null )
			MapAudio.Play( map.LeaveWater, origin );
		previousLiquid = kind;
		submerged = depth >= 3;
		suppliedAir = player.GetComponent<Biosuit>()?.Effective == true;
		var protection = player.GetComponent<Pentagram>();
		if ( !submerged )
		{
			float air = airUntil - Time.Now;
			bool urgent = air < 0 || (air < 10 && drowning > 0);
			if ( urgent ) nextTick = 0.5f;
			var gasp = urgent ? map.GaspUrgent : air < 9 ? map.Gasp : null;
			if ( gasp is not null ) MapAudio.Play( gasp, origin );
			airUntil = Time.Now + (protection is { Effective: true } ? System.MathF.Max( 12, protection.Expires ) : 12);
		}
		else if ( !suppliedAir && Time.Now + drowning * 0.5f > airUntil && nextDrown <= 0 )
		{
			int damage = System.Math.Max( drowning, 1 );
			if ( Difficulty.Current == Skill.Nightmare ) damage = (damage + 1) / 2;
			nextDrown = 1;
			if ( protection?.Effective != true ) drowning = System.Math.Min( drowning + 1, 15 );
			health.OnDamage( new DamageInfo( damage, map.GameObject, map.GameObject ) { Position = origin, Tags = ["drown"] } );
			if ( !IsValid || health.Health <= 0 ) return;
		}
		if ( suppliedAir ) airUntil = Time.Now + 12;

		if ( nextBurn > 0 ) return;
		if ( kind == LiquidMap.Liquid.Lava )
		{
			nextBurn = suppliedAir ? 1 : 0.2f;
			if ( !suppliedAir || map.Sample( origin + Vector3.Up * 17 ) == LiquidMap.Liquid.Lava )
				health.OnDamage( new DamageInfo( 10 * depth, map.GameObject, map.GameObject ) { Position = origin, Tags = ["burn"] } );
		}
		else if ( kind == LiquidMap.Liquid.Slime && !suppliedAir )
		{
			nextBurn = 1;
			health.OnDamage( new DamageInfo( 4 * depth, map.GameObject, map.GameObject ) { Position = origin, Tags = ["acid"] } );
		}
	}

	internal static (int Depth, LiquidMap.Liquid Kind) SampleWater( LiquidMap map, Vector3 feet, float height )
	{
		var floor = map.Sample( feet + Vector3.Up );
		var waist = map.Sample( feet + Vector3.Up * LiquidMap.WaistHeight( height ) );
		var eyes = map.Sample( feet + Vector3.Up * System.MathF.Min( 46, height ) );
		var lowerCorner = map.Sample( feet + new Vector3( -16, -16, 0 ) );
		var upperCorner = map.Sample( feet + new Vector3( 16, 16, System.MathF.Min( 56, height ) ) );
		int engineDepth = floor == LiquidMap.Liquid.Dry ? 0 : waist == LiquidMap.Liquid.Dry ? 1 : eyes == LiquidMap.Liquid.Dry ? 2 : 3;
		int samples = 0;
		var kind = floor;
		Count( waist );
		Count( lowerCorner );
		Count( upperCorner );
		Count( eyes );
		return (System.Math.Max( engineDepth, System.Math.Min( 3, samples ) ), kind);

		void Count( LiquidMap.Liquid sample )
		{
			if ( sample == LiquidMap.Liquid.Dry ) return;
			samples++;
			kind = (LiquidMap.Liquid)System.Math.Min( (int)kind, (int)sample );
		}
	}
}
