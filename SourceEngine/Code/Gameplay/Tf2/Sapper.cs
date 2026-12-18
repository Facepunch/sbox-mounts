using System;

namespace Source1.Tf2;

/// <summary>A planted sapper: disables its building and drains it 25 health a second. Host-owned and networked.</summary>
public sealed class Tf2Sapper : Component
{
	public const float DrainPerSecond = 25, MaxHealth = 100;

	[Sync( SyncFlags.FromHost )] public GameObject Target { get; set; }
	[Sync( SyncFlags.FromHost )] public float Health { get; set; } = MaxHealth;
	public GameObject Attacker { get; set; }
	public BaseCombatWeapon Weapon { get; set; }

	float _drain;
	SoundHandle _timer;

	internal static IEngineerBuilding BuildingOf( GameObject hit )
	{
		if ( !hit.IsValid() ) return null;
		if ( hit.GetComponentInParent<Dispenser>() is { } dispenser ) return dispenser;
		if ( hit.GetComponentInParent<Teleporter>() is { } teleporter ) return teleporter;
		return hit.GetComponentInParent<SentryGun>();
	}

	/// <summary>The sapper on this building, or null.</summary>
	public static Tf2Sapper On( GameObject building ) =>
		building.IsValid() ? building.Scene.GetAllComponents<Tf2Sapper>().FirstOrDefault( x => x.Target == building ) : null;

	/// <summary>Whether a sapper has this building shut down.</summary>
	public static bool IsSapped( GameObject building ) => On( building ).IsValid();

	internal static void Attach( IEngineerBuilding building, GameObject attacker, BaseCombatWeapon weapon )
	{
		var target = (building as Component).GameObject;
		var renderer = building switch { Dispenser d => d.Renderer, SentryGun g => g.Renderer, Teleporter t => t.Renderer, _ => null }
			?? target.GetComponentInChildren<SkinnedModelRenderer>();
		var go = new GameObject( false, "Sapper" );
		var place = renderer?.GetAttachment( "sapper_attach" );
		// Without an attachment, the sapper goes on the front face, halfway up.
		var bounds = target.GetBounds();
		go.WorldPosition = place?.Position ?? bounds.Center + target.WorldRotation.Forward * (bounds.Size.x * 0.5f);
		go.WorldRotation = place?.Rotation ?? target.WorldRotation;
		var sapper = go.AddComponent<Tf2Sapper>();
		sapper.Target = target;
		sapper.Attacker = attacker;
		sapper.Weapon = weapon;
		var model = go.AddComponent<SkinnedModelRenderer>();
		var loader = go.AddComponent<MountedModel>();
		loader.MountName = "tf2";
		loader.ModelPath = "models/buildables/sapper_placed.mdl";
		loader.Renderer = model;
		go.SetParent( target, true );
		go.Enabled = true;
		go.NetworkSpawn();
		sapper.Planted();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Planted()
	{
		if ( Application.IsDedicatedServer ) return;
		if ( Sounds.Sound( "Weapon_Sapper.Plant", "tf2" ) is { } plant ) GameObject.PlaySound( plant );
		if ( Sounds.Sound( "Weapon_Sapper.Timer", "tf2" ) is { } timer ) _timer = GameObject.PlaySound( timer );
	}

	/// <summary>A wrench hit, on the host: TF2's wrench takes 65 off a sapper.</summary>
	public void TakeHit( float damage )
	{
		if ( !Networking.IsHost ) return;
		Health -= damage;
		if ( Health <= 0 ) Remove();
	}

	void Remove()
	{
		Removed( WorldPosition );
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Removed( Vector3 position )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( Sounds.Sound( "Weapon_Sapper.Removed", "tf2" ) is { } sound ) Sound.Play( sound, position );
		var effect = MountedEffects.Spawn( "sapper_debris", new Transform( position ), "tf2" );
		if ( effect.IsValid() ) effect.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 3;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( !Target.IsValid() || Target.IsDestroyed )
		{
			GameObject.Destroy();
			return;
		}
		_drain += DrainPerSecond * Time.Delta;
		if ( _drain < 1 ) return;
		var whole = MathF.Floor( _drain );
		_drain -= whole;
		var info = new DamageInfo { Damage = whole, Position = WorldPosition, Attacker = Attacker.IsValid() ? Attacker : GameObject, Weapon = Weapon.IsValid() ? Weapon.GameObject : GameObject };
		foreach ( var damageable in Target.GetComponents<Component.IDamageable>() ) damageable.OnDamage( info );
	}

	protected override void OnDestroy()
	{
		_timer?.Stop( 0.1f );
		_timer = default;
		base.OnDestroy();
	}
}
