using GoldSrc.HalfLife;
using GoldSrc.Maps;

namespace GoldSrc.CryOfFear;

[Title( "Watro" ), Category( "Cry of Fear" )]
[NpcDefinition( "monster_watro", "watro", MonsterClass.AlienMonster, 150, 12, 72, 0,
	Mount = "cof", Movement = NpcMovement.Stationary, Attack = NpcAttack.Melee, Damage = 15, Blood = Npc.BloodColor.Red )]
public sealed class Watro : Npc
{
	const float ForwardOffset = 100;
	const float WakeRadius = 256;
	const float StrikeRadius = 128;
	const float StrikeDelay = 0.45f;

	[Property, Hide] public float RenderScale { get; set; } = 1;
	[Property, Hide] public float? WaterSurface { get; set; }
	[Sync( SyncFlags.FromHost )] bool Surfaced { get; set; }

	TimeUntil _nextScan;
	bool _didStrike;

	internal override StudioSequence RestSequence => Surfaced ? base.RestSequence : Find( "under" );
	internal override string[] ExtraActions => ["under", "appear", "attack"];

	internal override void ApplyMapProperties( Bsp.Entity entity )
	{
		// Spawn sets this even when a BSP provides a different health value.
		Health = Definition.Health;
		var scale = entity.GetFloat( "scale" );
		RenderScale = scale > 0 ? scale : 1;
	}

	internal override void OnModelLoaded( ModelLoader loader )
	{
		EyeHeight = 16;
		Renderer.LocalScale = Vector3.One * RenderScale;
	}

	protected override void Think()
	{
		if ( Find( "under" ) is null ) return;
		if ( Action == "attack" && !_didStrike && ActionTime >= StrikeDelay )
		{
			_didStrike = true;
			StrikePlayers();
		}
		if ( AdvanceAction() || _nextScan > 0 ) return;
		_nextScan = 0.1f;

		if ( !Surfaced )
		{
			if ( PlayersInReach( WakeRadius ).Any() && Find( "appear" ) is { } appear )
			{
				Splash();
				PlayAction( appear );
			}
			return;
		}

		if ( PlayersInReach( StrikeRadius ).Any() && Find( "attack" ) is { } attack )
		{
			_didStrike = false;
			EmitSound( "watro/watro_swing.wav", WorldPosition, attenuation: 0.8f );
			PlayAction( attack );
		}
	}

	IEnumerable<PlayerController> PlayersInReach( float radius )
	{
		var center = WorldPosition + WorldRotation.Forward * ForwardOffset;
		var squaredRadius = radius * radius;
		return Scene.GetAllComponents<PlayerController>().Where( player =>
			IsLiveTarget( player.GameObject ) && TargetHullBounds( player.GameObject ).ClosestPoint( center ).DistanceSquared( center ) <= squaredRadius );
	}

	void StrikePlayers()
	{
		foreach ( var player in PlayersInReach( StrikeRadius ).ToArray() )
		{
			if ( MapState.PlayerVitals( player ) is not { Health: > 0 } vitals ) continue;
			PunchPlayer( player, Vector3.Zero, new Angles( -10, 20, 20 ) );
			EmitSound( "watro/watro_hit.wav", WorldPosition, volume: 0.5f, attenuation: 0.8f );
			vitals.OnDamage( new DamageInfo( Definition.Damage, GameObject, GameObject ) { Origin = WorldPosition, Position = player.WorldPosition } );
		}
	}

	internal override void FinishAction( string name )
	{
		if ( name == "appear" ) Surfaced = true;
	}

	internal override void ModifyDamage( Component.IDamageable.DamageEvent hit )
	{
		if ( !Surfaced ) hit.Cancelled = true;
		else base.ModifyDamage( hit );
	}

	internal override StudioSequence SelectFlinch( Component.IDamageable.DamageEvent hit ) => null;
	internal override StudioSequence ChooseDeathSequence( ITagSet groups, Vector3 direction ) => Find( "disappear" );
	internal override bool AnchoredCorpse => true;
	internal override NpcCorpse AddCorpseComponent( GameObject go ) => go.AddComponent<WatroRetreat>();
	internal override void DeathSound() => Splash();

	void Splash()
	{
		EmitSound( "sewmo/out_water.wav", WorldPosition, pitch: Game.Random.Int( 95, 105 ) / 100f, attenuation: 0.8f );
		if ( WaterSurface is { } height )
			WatroRipple.Emit( WorldPosition.WithZ( height ) );
		else if ( WaterBody.Find( Scene, WorldPosition - Vector3.Up * 24 ) is { } water && water.IsValid() )
			WatroRipple.Emit( water.FromSurface( water.ToSurface( WorldPosition ).WithZ( 0 ) ) );
	}
}

[Hide]
public sealed class WatroRetreat : NpcCorpse
{
	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Networking.IsHost && Age >= 1 ) GameObject.Destroy();
	}
}

[Hide]
public sealed class WatroRipple : Component
{
	const float Lifetime = 1;
	TimeSince _age;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal static void Emit( Vector3 position )
	{
		if ( Application.IsDedicatedServer || Sandbox.Mounting.Directory.Get( "cof" ) is not GameMount mount ||
			mount.GetIndexedSprite( "waterring" ) is not { } ring ) return;
		var go = new GameObject( false, "Watro water ripple" )
		{
			NetworkMode = NetworkMode.Never,
			WorldPosition = position + Vector3.Up * 0.25f,
			WorldRotation = Rotation.FromPitch( 90 )
		};
		var renderer = go.AddComponent<SpriteRenderer>();
		renderer.Sprite = ring;
		renderer.Additive = true;
		renderer.Billboard = SpriteRenderer.BillboardMode.None;
		renderer.Lighting = false;
		go.AddComponent<WatroRipple>();
		go.Enabled = true;
	}

	protected override void OnStart() => _age = 0;

	protected override void OnUpdate()
	{
		if ( _age >= Lifetime )
		{
			GameObject.Destroy();
			return;
		}
		var t = (float)_age / Lifetime;
		var renderer = GetComponent<SpriteRenderer>();
		renderer.Size = Vector2.One * (32 + 96 * t);
		renderer.Color = Color.White.WithAlpha( 1 - t );
	}
}
