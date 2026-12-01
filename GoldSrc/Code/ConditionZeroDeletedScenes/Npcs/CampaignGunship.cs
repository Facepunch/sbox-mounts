using System;
using GoldSrc.HalfLife;
using GoldSrc.Maps;
using Sandbox.Npcs.Layers;

namespace GoldSrc.ConditionZeroDeletedScenes;

[Title( "Campaign Gunship" ), Category( "Condition Zero Deleted Scenes" )]
[NpcDefinition( "monster_apache", "props/blackhawk_gunship", MonsterClass.HumanMilitary, 250, 52, 52, 800,
	Mount = "czeror", ModelVariants = ["props/hind_gunship", "props/harrier_gunship"],
	MetalBody = true, Attack = NpcAttack.Bullet, Damage = 10, Range = 4092, Movement = NpcMovement.Flying )]
public sealed class CampaignGunship : ApacheNpc
{
	internal const string RocketModel = "models/hvr.mdl";
	internal const string CrashDebrisModel = "models/metalplategibs_green.mdl";
	const float WaypointRadius = 128;
	const float WaypointHeadingRadius = 250;
	const int WaitForTrigger = 0x04 | 0x40;
	const int NoWreckage = 0x08;

	[Property, Hide, Sync( SyncFlags.FromHost )] public bool WaitingForTrigger { get; set; }
	[Property, Hide] public bool UseMapFlight { get; set; }
	[Property, Hide] public bool CounterTerrorist { get; set; }
	[Property, Hide] public string ClassType { get; set; }
	[Property, Hide] public bool Quiet { get; set; }
	[Property, Hide] public bool Invulnerable { get; set; }
	[Property, Hide] public bool ShortCrash { get; set; }
	[Property, Hide] public string FlightTarget { get; set; }
	[Property, Hide] public string IdleSound { get; set; }
	[Property, Hide] public string FireSound { get; set; }
	[Property, Hide] public string DeathSoundSample { get; set; }

	float _flightSpeed;
	Vector3 _waypointHeading;
	Vector3 _lastTargetPosition;
	TimeSince _lastTargetSeen = 100;
	TimeSince _targetAcquired = 100;

	internal CampaignClass CampaignGroup => CampaignRelationships.Parse( ClassType, CounterTerrorist ? CampaignClass.Cts1 : CampaignClass.Ts1 );
	internal override MonsterClass Classification => CampaignRelationships.GoldSrcClass( CampaignGroup );
	internal override bool FlightActive => !WaitingForTrigger;
	internal override bool UsesFlightAttitude => UseMapFlight && Movement is GunshipFlightLayer;
	internal override FlightAim RememberedFlightAim => new( _lastTargetPosition, _lastTargetSeen, _targetAcquired );
	internal override string RotorSample => Quiet ? null : IdleSound ?? base.RotorSample;
	internal override string GunSample => Quiet ? null : FireSound ?? base.GunSample;
	internal override string CrashSample => Quiet ? null : DeathSoundSample ?? base.CrashSample;

	internal override void ApplyMapProperties( Bsp.Entity entity )
	{
		var direct = entity.ClassName == "monster_apache";
		UseMapFlight = true;
		WaitingForTrigger = direct && (entity.SpawnFlags & WaitForTrigger) != 0;
		ShortCrash = direct && (entity.SpawnFlags & NoWreckage) != 0;
		FlightTarget = direct ? entity.GetString( "target" ) : null;
		CounterTerrorist = entity.GetString( "classtype" ) == "CTS1";
		Quiet = entity.GetInt( "quiet" ) != 0;
		ApplyActorSettings( entity );
		IdleSound = ReadSample( entity, "idlesound" );
		FireSound = ReadSample( entity, "firesound" );
		DeathSoundSample = ReadSample( entity, "deathsound" );
	}

	internal void ApplyActorSettings( Bsp.Entity entity )
	{
		if ( entity.Has( "classtype" ) ) ClassType = entity.GetString( "classtype" )?.ToUpperInvariant();
		Invulnerable = entity.GetInt( "invulnerable", Invulnerable ? 1 : 0 ) != 0;
	}

	internal override void ModifyDamage( Component.IDamageable.DamageEvent damage )
	{
		if ( Invulnerable ) damage.Cancelled = true;
		else base.ModifyDamage( damage );
	}

	internal override string MapModel( Bsp.Entity entity ) =>
		entity.GetString( "monstermodel" ) ?? entity.GetString( "model" );

	internal override void OnModelLoaded( ModelLoader loader )
	{
		base.OnModelLoaded( loader );
		if ( Sandbox.Mounting.Directory.Get( Definition.Mount ) is GameMount mount && mount.FindMountPath( RocketModel ) is { } path )
			ProjectilePath = $"mount://{mount.Ident}/{path}.vmdl";
	}

	internal override void PlaceAtSpawn()
	{
		if ( !UseMapFlight ) base.PlaceAtSpawn();
	}

	internal void StartFlight()
	{
		if ( Networking.IsHost ) WaitingForTrigger = false;
	}

	internal sealed record SavedFlight( bool Waiting, string Target, float Speed, Vector3 Velocity,
		Angles TurnRate = default, float Lift = 0, Vector3 Heading = default, Vector3 LastTarget = default, float SeenAgo = 100, float AcquiredAgo = 100 );

	internal SavedFlight CaptureFlight()
	{
		var flight = Movement as GunshipFlightLayer;
		return new( WaitingForTrigger, FlightTarget, _flightSpeed, flight?.Velocity ?? default, flight?.TurnRate ?? default,
			flight?.Lift ?? 0, _waypointHeading, _lastTargetPosition, _lastTargetSeen, _targetAcquired );
	}

	internal void RestoreFlight( SavedFlight saved )
	{
		if ( saved is null ) return;
		WaitingForTrigger = saved.Waiting;
		FlightTarget = saved.Target;
		_flightSpeed = saved.Speed;
		_waypointHeading = saved.Heading;
		_lastTargetPosition = saved.LastTarget;
		_lastTargetSeen = saved.SeenAgo;
		_targetAcquired = saved.AcquiredAgo;
		if ( Movement is GunshipFlightLayer flight ) flight.Restore( saved.Velocity, saved.TurnRate, saved.Lift );
	}

	internal override bool FollowFlightPath( GameObject enemy )
	{
		if ( !UseMapFlight || Movement is not GunshipFlightLayer flight ) return false;

		var map = GetComponent<Monster>()?.Map;
		var node = !string.IsNullOrEmpty( FlightTarget ) && map.IsValid() ? map.Find( FlightTarget ) as PathNode : null;
		if ( node.IsValid() )
		{
			_waypointHeading = node.WorldRotation.Forward;
			if ( WorldPosition.Distance( node.WorldPosition ) < WaypointRadius )
			{
				node = node.Next;
				FlightTarget = node.IsValid() ? node.TargetName : null;
				if ( node.IsValid() ) _waypointHeading = node.WorldRotation.Forward;
			}
		}

		if ( enemy.IsValid() )
		{
			if ( _lastTargetSeen > 5 ) _targetAcquired = 0;
			_lastTargetPosition = enemy.GetBounds().Center;
			_lastTargetSeen = 0;
		}

		var destination = node.IsValid() ? node.WorldPosition : WorldPosition;
		var towardWaypoint = destination - WorldPosition;
		var heading = _waypointHeading.IsNearlyZero() ? WorldRotation.Forward : _waypointHeading;
		if ( towardWaypoint.Length > WaypointHeadingRadius )
		{
			heading = towardWaypoint.Normal;
			var towardEnemy = (_lastTargetPosition - WorldPosition).Normal;
			if ( _lastTargetSeen < 90 && heading.Dot( towardEnemy ) > 0.25f ) heading = towardEnemy;
		}
		_flightSpeed = MathF.Min( _flightSpeed + 5, Definition.Speed );
		flight.Steer( destination, heading, _flightSpeed );
		return true;
	}

	internal override void OnAircraftGunFired()
	{
		if ( UsesFlightAttitude ) _flightSpeed = MathF.Min( _flightSpeed, 400 );
	}

	static string ReadSample( Bsp.Entity entity, string key )
	{
		var value = entity.GetString( key )?.Replace( '\\', '/' );
		if ( string.IsNullOrEmpty( value ) || value.Equals( "default", StringComparison.OrdinalIgnoreCase ) ) return null;
		return value.StartsWith( "sound/", StringComparison.OrdinalIgnoreCase ) ? value["sound/".Length..] : value;
	}
}
