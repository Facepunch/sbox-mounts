namespace IWEngine.CallOfDuty;

/// <summary>Artillery that someone has called for: shells that come down around a place, one after the other. The host counts them and everyone sees them.</summary>
[Title( "Call of Duty Artillery" ), Category( "Call of Duty" ), Icon( "crisis_alert" )]
public sealed class Barrage : Component
{
	const float Height = 4000, Warning = 1.1f, HearTeam = 1000;

	/// <summary>Whose work a kill is, for the list of those.</summary>
	[Property] public string GunName { get; set; }

	GameObject _attacker;
	GunKind _kind;
	string _voice;
	int _left;
	TimeUntil _next;
	bool _first = true;
	Vector3? _falls;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;

	internal static void Begin( GunKind kind, PlayerController caller, Vector3 at )
	{
		var thing = caller.Scene.CreateObject( false );
		thing.Name = "Artillery";
		thing.NetworkMode = NetworkMode.Never;
		thing.Flags |= GameObjectFlags.NotSaved;
		thing.WorldPosition = at;
		var barrage = thing.AddComponent<Barrage>();
		(barrage.GunName, barrage._kind, barrage._attacker, barrage._voice) = (kind.Id, kind, caller.GameObject, Match.VoiceOf( caller ));
		barrage._left = kind.Weapon.Count( "projectileCount" );
		barrage._next = kind.Weapon.Number( "projectileDelay", 6000 ) / 1000 - Warning;
		thing.Enabled = true;
		Speak( $"{barrage._voice}_fire_mission", caller, 0 );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !_next || _kind is null ) return;
		var gun = _kind.Weapon;
		if ( _falls is { } at )
		{
			_falls = null;
			Hit( gun, at );
			if ( --_left <= 0 ) GameObject.Destroy();
			_next = MathF.Max( 0.05f, Game.Random.Float( gun.Number( "projectileSpacingMin", 300 ), gun.Number( "projectileSpacingMax", 1800 ) ) / 1000 - Warning );
			return;
		}
		if ( _first )
		{
			_first = false;
			if ( _attacker.IsValid() && _attacker.GetComponent<PlayerController>() is { } caller ) Speak( $"{_voice}_incoming", caller, HearTeam );
		}
		float angle = Game.Random.Float( MathF.Tau ), off = MathF.Sqrt( Game.Random.Float() ) * gun.Number( "projectileRadius", 850 );
		_falls = WorldPosition + new Vector3( MathF.Cos( angle ) * off, MathF.Sin( angle ) * off, 0 );
		_next = Warning;
		Whistle( _falls.Value );
	}

	void Hit( Formats.WeaponFile gun, Vector3 at )
	{
		// From the sky, so that roofs keep those below them safe
		var trace = Scene.Trace.Ray( at + Vector3.Up * Height, at + Vector3.Down * Height ).WithCollisionRules( "bullet" ).WithoutTags( "player", "playercontroller", "npc", "trigger", "playerclip", "projectile", EnemySoldier.PassableTag );
		var hit = trace.Run();
		if ( !hit.Hit || hit.StartedSolid ) return;
		var place = hit.HitPosition + hit.Normal * 4;
		Burst( place, hit.Normal, MapFiller.GroundOf( hit.GameObject, hit.Surface ) );
		Blasts.Hurt( gun.ExplosionRadius, gun.ExplosionDamage, gun.ExplosionEdgeDamage, place, GameObject, _attacker, GameObject, float.MaxValue, true );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Whistle( Vector3 at ) => Mount?.Sounds?.PlayAt( "shell_incoming", at );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Burst( Vector3 at, Vector3 normal, string ground )
	{
		if ( Application.IsDedicatedServer || Mount is not { } mount ) return;
		mount.Sounds.PlayOn( "artillery_explode", ground, at );
		Effects.Play( Game.ActiveScene, mount.ImpactOf( "artillery_explode", ground ) ?? mount.ImpactOf( "artillery_explode", "default" ), at, normal );
	}

	/// <summary>The radio, for whoever called and those on the same side close by.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Speak( string line, PlayerController caller, float reach )
	{
		if ( Match.Hears( caller, reach ) ) Mount?.Sounds?.PlayFlat( line );
	}
}
