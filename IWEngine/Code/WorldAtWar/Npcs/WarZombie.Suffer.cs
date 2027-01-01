namespace IWEngine.WorldAtWar;

// What special weapons do to them
public sealed partial class WarZombie
{
	const string Bolt = "maps/zombie/fx_zombie_tesla_bolt_secondary", Shock = "maps/zombie/fx_zombie_tesla_shock", LaterShock = "maps/zombie/fx_zombie_tesla_shock_secondary", Eyes = "maps/zombie/fx_zombie_tesla_shock_eyes";
	const float FirstBurn = 2, FlameTime = 12;

	/// <summary>What's left of it.</summary>
	SkinnedModelRenderer _corpse;
	bool _burning;
	TimeUntil _nextBurn;
	float _fullHealth;
	GameObject _culprit, _tool;

	internal bool CanSuffer => this.IsValid() && _ready && !Dying && Health > 0;
	internal bool IsHound => Fall == ZombieFall.Vanish;
	internal Vector3 Middle => WorldPosition + Vector3.Up * (IsCrawling ? 14 : EyeHeight * 0.7f);
	Vector3? IBlastTarget.Middle => Middle;
	internal Vector3 HeadPosition => Renderer.IsValid() && Renderer.TryGetBoneTransform( "j_head", out var head ) ? head.Position : WorldPosition + Mouth;

	/// <summary>Where a bone is, also once it's dead.</summary>
	Transform? PlaceOf( string bone )
	{
		var body = _corpse.IsValid() ? _corpse : Renderer;
		return body.IsValid() && body.TryGetBoneTransform( bone, out var place ) ? place.WithScale( 1 ) : null;
	}

	/// <summary>Lightning that comes over from another one.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal void ShowBolt( Vector3 from, float time )
	{
		if ( Application.IsDedicatedServer ) return;
		TimeSince since = 0;
		var to = Middle;
		Library?.PlayAt( "tesla_bounce", from );
		Effects.PlayOn( Scene, Bolt, () =>
		{
			if ( this.IsValid() ) to = Middle;
			return since < time ? new Transform( Vector3.Lerp( from, to, since / time ), Rotation.LookAt( to - from ) ) : null;
		} );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal void ShowShock( bool later )
	{
		if ( Application.IsDedicatedServer ) return;
		Effects.PlayOn( Scene, later ? LaterShock : Shock, () => PlaceOf( IsHound ? "j_spine1" : "j_spineupper" ) );
		if ( !IsHound ) Effects.PlayOn( Scene, Eyes, () => PlaceOf( "j_eyeball_le" ) );
		Library?.PlayAt( "imp_tesla", Middle );
	}

	/// <summary>Catch fire, which goes on hurting until it's dead.</summary>
	internal void Burn( GameObject attacker, GameObject weapon )
	{
		if ( !CanSuffer ) return;
		(_culprit, _tool) = (attacker, weapon);
		if ( _burning ) return;
		_burning = true;
		_nextBurn = FirstBurn;
		_fullHealth = MathF.Max( Health, _fullHealth );
		ShowFire();
	}

	void TendFire()
	{
		if ( !_burning || !_nextBurn || !CanSuffer ) return;
		_nextBurn = Game.Random.Float( 1, 3 );
		var damage = new DamageInfo { Damage = _fullHealth * Game.Random.Float( 0.2f, 0.3f ), Attacker = _culprit.IsValid() ? _culprit : null, Weapon = _tool.IsValid() ? _tool : null, Origin = WorldPosition, Position = Middle };
		damage.Tags.Add( "burn" );
		((IDamageable)this).OnDamage( damage );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowFire()
	{
		if ( Application.IsDedicatedServer ) return;
		TimeSince since = 0;
		Effects.PlayOn( Scene, FlameStream.Burning, () => since < FlameTime ? PlaceOf( IsHound ? "j_spine1" : "j_spinelower" ) : null );
	}
}
