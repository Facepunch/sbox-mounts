using GoldSrc.HalfLife;

namespace GoldSrc.CryOfFear;

[Title( "Book Simon (Sledgehammer)" ), Category( "Cry of Fear" )]
[NpcDefinition( "monster_booksimonsledgehammer", "booksimon", MonsterClass.AlienMonster, 50, 4, 72, 170,
	Mount = "cof", ModelVariants = ["booksimon_m"], Attack = NpcAttack.Melee, Damage = 30, Range = 70, Blood = Npc.BloodColor.Red )]
public sealed class BookSimonSledgehammer : CryOfFearMeleeNpc
{
	const int FlareMelee = 31;
	const int HammerBody = 14;

	[Property, Hide] public bool Scripted { get; set; }
	[Property, Hide] public string HealthTarget { get; set; }
	[Sync( SyncFlags.FromHost )] bool FlareLit { get; set; }

	FlareEffects _flare;
	bool UsesFlare => !Scripted && Find( "sledgeflare_idle" ) is not null;
	StudioSequence RunSequence => Find( UsesFlare ? "sledgeflare_run" : "run_sledgehammer" ) ?? Find( "run" );
	internal override int EffectiveBody => HammerBody;
	internal override StudioSequence RestSequence => Find( UsesFlare ? "sledgeflare_idle" : "idle_sledgehammer" ) ?? base.RestSequence;
	internal override StudioSequence MovementSequence( float speed ) => speed > 12 ? RunSequence : null;
	internal override IEnumerable<StudioSequence> ExtraSequences => [RestSequence, RunSequence, ..Activities( UsesFlare ? FlareMelee : Melee )];
	internal override StudioSequence SelectMeleeSequence( GameObject target ) => WeightedActivity( UsesFlare ? FlareMelee : Melee );

	internal override void OnModelLoaded( ModelLoader loader ) => EyeHeight = 28;

	internal override void ApplyMapProperties( Bsp.Entity entity )
	{
		Scripted = entity.GetFloat( "frags" ) != 0;
		HealthTarget = entity.GetString( "message" );
	}

	internal override void Engage( GameObject target )
	{
		if ( UsesFlare && !FlareLit )
		{
			FlareLit = true;
			EmitSound( "weapons/flare/flare_ignite.wav", WorldPosition, attenuation: 0.8f );
		}
		if ( !Scripted ) base.Engage( target );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !FlareLit || Health <= 0 || Renderer?.GetAttachment( "attachment3" ) is not { } tip ) return;
		_flare ??= new FlareEffects( GameObject );
		_flare.Update( Sandbox.Mounting.Directory.Get( "cof" ) as GameMount, tip.Position );
	}

	protected override void OnDisabled()
	{
		_flare?.Stop();
		base.OnDisabled();
	}

	protected override void OnDeath( Component.IDamageable.DeathEvent death )
	{
		_flare?.Stop();
		base.OnDeath( death );
	}

	internal override bool Pursue( Vector3 goal )
	{
		var pace = RunSequence is { GroundSpeed: > 0 } run ? run.GroundSpeed / Definition.Speed : 1;
		return MoveToward( goal, AttackRange * 0.5f, pace );
	}

	internal override void ModifyDamage( Component.IDamageable.DamageEvent hit )
	{
		base.ModifyDamage( hit );
		BookSimonHealth.ScaleBulletHit( hit );
	}

	protected override void OnDamaged( Component.IDamageable.DamageEvent hit )
	{
		base.OnDamaged( hit );
		BookSimonHealth.FindFor( this, HealthTarget )?.ApplyDamage( hit.AcceptedDamage, Health <= 0, hit.Instigator );
	}

	internal override void HandleActionEvent( int id )
	{
		if ( id is not (1 or 2 or 3) ) return;
		var victim = TraceMelee( AttackRange, id == 1 ? Definition.Damage : 1, "club", out _ );
		if ( !victim.IsValid() ) return;

		EmitSound( "weapons/sledgehammer/sledgehammer_hitbody.wav", WorldPosition, pitch: Game.Random.Int( 95, 105 ) / 100f );
		if ( id == 1 ) return;

		var kill = new DamageInfo( float.MaxValue, GameObject, GameObject ) { Position = victim.WorldPosition };
		kill.Tags.Add( "club" );
		kill.Tags.Add( "nevergib" );
		((IDamageable)victim).OnDamage( kill );
	}
}
