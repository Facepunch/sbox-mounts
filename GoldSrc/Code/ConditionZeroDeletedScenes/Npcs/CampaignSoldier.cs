using System;
using GoldSrc.HalfLife;
using GoldSrc.Maps;

namespace GoldSrc.ConditionZeroDeletedScenes;

[Hide]
public abstract class CampaignSoldier : TalkingNpc, Component.IPressable
{
	[Property, Hide] public int Head { get; set; } = -1;
	[Property, Hide] public bool HoldPosition { get; set; }
	[Property, Hide] public bool Wander { get; set; }
	[Property, Hide] public float WeaponRange { get; set; }
	[Property, Hide] public float WeaponAccuracy { get; set; }

	[Property, Hide, Sync( SyncFlags.FromHost )] public string IdleClip { get; set; }
	[Property, Hide, Sync( SyncFlags.FromHost )] public string UseTarget { get; set; }
	[Property, Hide] public string DeathClip { get; set; }
	[Property, Hide] public string DeathTrigger { get; set; }
	[Property, Hide] public bool Invulnerable { get; set; }
	[Property, Hide] public bool Unkillable { get; set; }
	[Property, Hide] public bool SilentDeath { get; set; }
	[Property, Hide] public string ClassType { get; set; }
	[Property, Hide] public string ForcedTarget { get; set; }

	internal CampaignClass CampaignGroup => CampaignRelationships.Parse( ClassType,
		IsCounterTerrorist ? CampaignClass.Cts1 : CampaignClass.Ts1 );
	internal override MonsterClass Classification => CampaignRelationships.GoldSrcClass( CampaignGroup );
	internal bool IsCounterTerrorist => Definition.Classification == MonsterClass.PlayerAlly;
	internal abstract int WeaponBodyGroup { get; }
	internal override IEnumerable<StudioSequence> ExtraSequences =>
		[.. base.ExtraSequences, Find( RappelSequence ), Find( RappelAttack ), Find( RappelLanding ), Find( IdleClip ), Find( DeathClip )];
	internal override StudioSequence RestSequence => Find( IdleClip ) ?? base.RestSequence;
	internal override StudioSequence ChooseDeathSequence( ITagSet groups, Vector3 direction ) =>
		Find( DeathClip ) ?? base.ChooseDeathSequence( groups, direction );
	internal override float SightRange => 4096;
	internal override float ViewDot => IsCounterTerrorist ? 0.1f : -0.7f;
	internal override void OnModelLoaded( ModelLoader loader )
	{
		base.OnModelLoaded( loader );
		EyeHeight = 55;
	}

	internal override void ApplyMapProperties( Bsp.Entity entity )
	{
		Head = entity.GetInt( "head", -1 );
		ApplyActorSettings( entity );
		var healthMultiplier = entity.GetFloat( "healthmult", 1 );
		if ( healthMultiplier > 0 ) Health *= healthMultiplier;
		Wander = entity.GetInt( "wander" ) != 0;
		if ( HoldPosition || entity.GetInt( "dontfall" ) != 0 ) HoldMapPosition();
	}

	internal void ApplyActorSettings( Bsp.Entity entity )
	{
		if ( entity.Has( "idleanim" ) ) IdleClip = entity.GetString( "idleanim" );
		if ( entity.Has( "usetarget" ) ) UseTarget = entity.GetString( "usetarget" );
		if ( entity.Has( "deathanim" ) ) DeathClip = entity.GetString( "deathanim" );
		if ( entity.Has( "deathtrigger" ) ) DeathTrigger = entity.GetString( "deathtrigger" );
		if ( entity.Has( "classtype" ) ) ClassType = entity.GetString( "classtype" )?.ToUpperInvariant();
		if ( entity.Has( "forcedtarget" ) )
		{
			var target = entity.GetString( "forcedtarget" );
			ForcedTarget = target is "0" or "none" ? null : target;
		}
		if ( entity.Has( "cantmove" ) )
		{
			HoldPosition = entity.GetInt( "cantmove" ) != 0;
			if ( HoldPosition && !PerformingScript ) Movement?.Stop();
		}
		Invulnerable = entity.GetInt( "invulnerable", Invulnerable ? 1 : 0 ) != 0;
		Unkillable = entity.GetInt( "unkillable", Unkillable ? 1 : 0 ) != 0;
		SilentDeath = entity.GetInt( "silentdeath", SilentDeath ? 1 : 0 ) != 0;
		WeaponRange = entity.GetFloat( "weaponrange", WeaponRange );
		WeaponAccuracy = entity.GetFloat( "weaponaccuracy", WeaponAccuracy );
	}

	internal override GameObject FindVisibleEnemy()
	{
		if ( ForcedTarget is { } name )
		{
			var map = GetComponent<Monster>()?.Map;
			var target = map.IsValid() ? map.Find( name )?.GameObject : null;
			if ( target is null && name == "player" )
				target = Scene.GetAllComponents<PlayerController>().FirstOrDefault( x => IsAlive( x.GameObject ) )?.GameObject;
			if ( target != GameObject && IsAlive( target ) ) return target;

			ForcedTarget = null;
		}
		return base.FindVisibleEnemy();

		static bool IsAlive( GameObject target ) => target.IsValid() &&
			target.GetComponentInChildren<Component.IDamageable>() is { Health: > 0 } and Component { Active: true };
	}

	internal override Vector3 AimAt( GameObject target ) =>
		target.GetComponent<BreakableBrush>() is not null ? target.GetBounds().Center : base.AimAt( target );

	bool CanUse => Health > 0 && !string.IsNullOrEmpty( UseTarget ) && UseTarget != "none";
	bool IPressable.CanPress( IPressable.Event e ) => CanUse;
	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => CanUse ? new( "Talk", "chat", null ) : null;

	bool IPressable.Press( IPressable.Event e )
	{
		if ( !CanUse ) return false;
		Use( e.Source.GameObject );
		return true;
	}

	[Rpc.Host]
	void Use( GameObject source )
	{
		var player = source?.GetComponentInParent<PlayerController>();
		if ( !CanUse || !player.IsValid() || player.WorldPosition.DistanceSquared( WorldPosition ) > 160 * 160 ||
			(Rpc.Caller is not null && (player.Network.Owner ?? Connection.Local) != Rpc.Caller) ) return;
		GetComponent<Monster>()?.FireAnimationTarget( UseTarget, player.GameObject );
	}

	internal override void ModifyDamage( Component.IDamageable.DamageEvent damage )
	{
		if ( Invulnerable )
		{
			damage.Cancelled = true;
			return;
		}
		base.ModifyDamage( damage );
		if ( Unkillable ) damage.AcceptedDamage = Math.Clamp( damage.AcceptedDamage, 0, MathF.Max( 0, Health - 1 ) );
	}

	internal override void DeathSound()
	{
		if ( !SilentDeath ) base.DeathSound();
	}

	protected override void OnDeath( Component.IDamageable.DeathEvent death )
	{
		var actor = GetComponent<Monster>();
		if ( actor.IsValid() && !string.IsNullOrEmpty( DeathTrigger ) && DeathTrigger != actor.DeathTarget )
			actor.FireAnimationTarget( DeathTrigger );
		base.OnDeath( death );
	}

	protected float SpreadFor( float fallback ) => WeaponAccuracy > 0 ? MathF.Sin( WeaponAccuracy * MathF.PI / 360 ) : fallback;

	internal override string MapModel( Bsp.Entity entity ) =>
		entity.GetString( "monstermodel" ) is { Length: > 0 } model ? model : entity.GetString( "model" );

	internal override void ApplyEquipment()
	{
		var parts = Renderer.Model.Parts.All;
		var weapons = parts.FirstOrDefault( part => part.Name == "weapons" );
		if ( weapons is not null && WeaponBodyGroup < weapons.Choices.Count )
			Renderer.SetBodyGroup( weapons.Name, WeaponBodyGroup );

		var heads = parts.FirstOrDefault( part => part.Name == "heads" );
		if ( heads is not null && Head >= 0 && Head < heads.Choices.Count )
			Renderer.SetBodyGroup( heads.Name, Head );
	}

	internal override void IdleMovement()
	{
		if ( Wander && !HoldPosition ) base.IdleMovement();
	}

	internal override bool Pursue( Vector3 goal ) => !HoldPosition && base.Pursue( goal );
}
