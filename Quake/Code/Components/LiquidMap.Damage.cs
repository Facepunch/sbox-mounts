namespace Quake;

public sealed partial class LiquidMap
{
	[Property] public string EnterWater { get; set; }
	[Property] public string EnterSlime { get; set; }
	[Property] public string EnterLava { get; set; }
	[Property] public string LeaveWater { get; set; }
	[Property] public string Gasp { get; set; }
	[Property] public string GaspUrgent { get; set; }

	internal sealed class Exposure( float now )
	{
		private float airUntil = now + 12, nextDrown, nextBurn;
		private int drownDamage = 2;

		internal float AirRemaining( float time ) => airUntil - time;

		internal (int Drowning, int Burn) Tick( float time, int depth, Liquid kind, bool suited, bool suppliedAir, bool lavaSuit = false )
		{
			int drowning = 0, burn = 0;
			if ( depth < 3 || suited || suppliedAir || lavaSuit )
			{
				airUntil = time + 12;
				drownDamage = 2;
			}
			else if ( time > airUntil && time >= nextDrown )
			{
				drownDamage += 2;
				if ( drownDamage > 15 ) drownDamage = 10;
				drowning = drownDamage;
				nextDrown = time + 1;
			}

			if ( !lavaSuit && time >= nextBurn && (kind == Liquid.Lava || kind == Liquid.Slime && !suited) )
			{
				burn = (kind == Liquid.Lava ? 10 : 4) * depth;
				nextBurn = time + (kind == Liquid.Lava && !suited ? 0.2f : 1f);
			}
			return (drowning, burn);
		}
	}

	private readonly Dictionary<PlayerController, Exposure> exposures = [];
	private TimeUntil nextCheck;

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || nextCheck > 0 ) return;
		nextCheck = 0.1f;
		foreach ( var player in exposures.Keys )
			if ( !player.IsValid() || !player.Active ) exposures.Remove( player );

		foreach ( var player in Scene.GetAll<PlayerController>() )
		{
			if ( player.GetComponent<Mods.Copper.PlayerHealth>()?.Difficulty?.Liquids == this ) continue;
			var feet = player.WorldPosition + Vector3.Up;
			if ( player.Body.IsValid() && player.Body.Tags.Has( "noclip" ) || CampaignLoadout.Vitals( player ) is not { Health: > 0 } actor )
			{
				exposures.Remove( player );
				continue;
			}
			var kind = Sample( feet );
			if ( kind == Liquid.Dry )
			{
				if ( exposures.Remove( player, out var previous ) )
				{
					Breathe( previous, feet );
					if ( LeaveWater is not null ) MapAudio.Play( LeaveWater, feet );
				}
				continue;
			}
			if ( !exposures.TryGetValue( player, out var exposure ) )
			{
				exposures[player] = exposure = new Exposure( Time.Now );
				var entry = kind switch { Liquid.Slime => EnterSlime, Liquid.Lava => EnterLava, _ => EnterWater };
				if ( entry is not null ) MapAudio.Play( entry, feet );
			}
			var waist = player.WorldPosition + Vector3.Up * WaistHeight( player.CurrentHeight );
			int depth = 1;
			if ( Sample( waist ) != Liquid.Dry )
			{
				var head = player.WorldPosition + Vector3.Up * System.MathF.Min( 46, player.CurrentHeight );
				depth = Sample( head ) == Liquid.Dry ? 2 : 3;
			}
			if ( depth < 3 ) Breathe( exposure, feet );
			var wetsuit = player.GetComponent<Mods.Hipnotic.Wetsuit>();
			bool suppliedAir = wetsuit is { Effective: true };
			if ( suppliedAir && depth >= 2 ) wetsuit.Breathe();
			bool lavaSuit = player.GetComponent<Mods.Mg3.LavaSuit>() is { Effective: true };
			var (drown, burn) = exposure.Tick( Time.Now, depth, kind, player.GetComponent<Biosuit>()?.Effective == true, suppliedAir, lavaSuit );
			if ( drown > 0 ) actor.OnDamage( new DamageInfo( drown, GameObject, GameObject ) { Position = feet, Tags = ["drown"] } );
			if ( burn > 0 && player.IsValid() && actor.Health > 0 )
				actor.OnDamage( new DamageInfo( burn, GameObject, GameObject ) { Position = feet, Tags = [kind == Liquid.Lava ? "burn" : "acid"] } );
		}
	}

	private void Breathe( Exposure exposure, Vector3 position )
	{
		float air = exposure.AirRemaining( Time.Now );
		var sound = air < 0 ? GaspUrgent : air < 9 ? Gasp : null;
		if ( sound is not null ) MapAudio.Play( sound, position );
	}
}
