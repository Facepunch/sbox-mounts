using Sandbox;
using System;

namespace UnrealEngine2.KillingFloor.Components;

/// <summary>
/// Burning, following KF's rules (<c>KFMonster.TakeDamage</c> / <c>TakeFireDamage</c>): fire damage, or a few smaller
/// licks of it, sets a Zed alight for 10 one-second ticks. Each tick deals the strongest recent fire hit plus 3–4, and
/// the Zed moves 20% slower until the flames go out. Fire damage is any <see cref="DamageInfo"/> tagged <c>burn</c>
/// (flamethrower tendrils, Husk gun and flare shots) or <see cref="Ignite"/> (Trenchgun, incendiary MAC-10 bullets).
/// </summary>
public sealed partial class KfZed
{
	const int BurnTicks = 10;

	/// <summary>KF's flames on a burning Zed (<c>BurnEffect</c>, KFMonsterFlame), drawn on every client.</summary>
	[Property, Group( "Effects" )] public GameObject BurnEffect { get; set; }

	// KF spawns the flame particles on the Zed's skeleton (UseSkeletalLocationAs=PTSU_SpawnOffset); one effect on
	// each of these bones gives the same look.
	static readonly string[] FlameBones = ["Spine2", "Head", "ForeArm", "Thigh", "Calf"];
	readonly System.Collections.Generic.List<(GameObject Effect, string Bone)> _flames = new();

	/// <summary>True while the Zed is on fire.</summary>
	[Sync( SyncFlags.FromHost )] public bool IsBurning { get; private set; }

	int _burnTicksLeft;
	float _lastBurnDamage;
	int _heat;
	GameObject _burnInstigator;
	TimeUntil _nextBurnTick;
	bool _applyingBurn;

	/// <summary>Fire damage landed on this Zed: may set it alight, and makes the burn hotter if this hit was stronger.</summary>
	public void Ignite( float damage, GameObject attacker )
	{
		if ( IsProxy || Health <= 0 ) return;
		if ( _burnTicksLeft <= 0 || damage > _lastBurnDamage ) _lastBurnDamage = damage;
		if ( _burnTicksLeft > 0 ) return;
		// KF needs one strong hit (15+) or a few weak ones (more than 4) before the flames take.
		if ( _heat > 4 || damage >= 15 )
		{
			_burnTicksLeft = BurnTicks;
			_burnInstigator = attacker;
			_nextBurnTick = 1;
			IsBurning = true;
			ApplySpeed();
		}
		else _heat++;
	}

	void UpdateBurnEffect()
	{
		if ( Application.IsDedicatedServer ) return;
		bool burning = IsBurning && Health > 0 && BurnEffect is not null && Renderer.IsValid();
		if ( burning && _flames.Count == 0 )
		{
			foreach ( var bone in Renderer.Model.Bones.AllBones )
			{
				if ( !Array.Exists( FlameBones, b => bone.Name.Contains( b, StringComparison.OrdinalIgnoreCase ) ) ) continue;
				var flame = BurnEffect.Clone( new CloneConfig { StartEnabled = true } );
				flame.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
				// KF has one burning effect, and so one light, per Zed: keep it on the first flame only.
				if ( _flames.Count > 0 )
				{
					foreach ( var lamp in flame.GetComponentsInChildren<PointLight>() ) lamp.Destroy();
					foreach ( var flicker in flame.GetComponentsInChildren<KfLightFlicker>() ) flicker.Destroy();
				}
				_flames.Add( (flame, bone.Name) );
				if ( _flames.Count >= 8 ) break;
			}
		}
		else if ( !burning && _flames.Count > 0 )
		{
			// Let the last flames burn out, as KF's FlamingFXs.Kill() does.
			using var scope = Scene.Push();
			foreach ( var (flame, _) in _flames )
				if ( flame.IsValid() ) { Component.ITemporaryEffect.DisableLoopingEffects( flame ); flame.AddComponent<TemporaryEffect>(); }
			_flames.Clear();
		}
		foreach ( var (flame, bone) in _flames )
			if ( flame.IsValid() && Renderer.TryGetBoneTransform( bone, out var tx ) ) flame.WorldPosition = tx.Position;
	}

	protected override void OnDestroy()
	{
		foreach ( var (flame, _) in _flames ) flame?.Destroy();
		_flames.Clear();
		base.OnDestroy();
	}

	void BurnThink()
	{
		if ( IsProxy || _burnTicksLeft <= 0 || _nextBurnTick > 0 ) return;
		_nextBurnTick = 1;
		_burnTicksLeft--;
		var info = new DamageInfo( _lastBurnDamage + Game.Random.Int( 3, 4 ), _burnInstigator, null ) { Position = WorldPosition + Vector3.Up * 40 };
		info.Tags.Add( "burn" );
		_applyingBurn = true;
		try { (this as Component.IDamageable).OnDamage( info ); }
		finally { _applyingBurn = false; }
		if ( _burnTicksLeft <= 0 )
		{
			IsBurning = false;
			_heat = 0;
			ApplySpeed();
		}
	}

	/// <summary>Fire damage from a projectile or blast (tagged <c>burn</c>) feeds <see cref="Ignite"/>.</summary>
	void BurnOnDamaged( IDamageable.DamageEvent e )
	{
		if ( _applyingBurn || e.DamageInfo is not { } info || !info.Tags.Has( "burn" ) ) return;
		Ignite( info.Damage, e.Instigator );
	}
}
