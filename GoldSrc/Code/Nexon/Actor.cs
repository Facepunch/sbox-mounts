using GoldSrc.HalfLife;

namespace GoldSrc.Nexon;

[Title( "Counter-Strike Nexon NPC" )]
public class Actor : Npc
{
	internal NexonActor Data => (Sandbox.Mounting.Directory.Get( "csnz" ) as NexonMount)?.Actors.GetValueOrDefault( ClassName ?? "" );
	internal override NpcDefinitionAttribute Definition => Data?.Definition;
	internal override NpcSounds Sounds => Data?.Sounds ?? base.Sounds;
	internal override float? AttackInterval => Data?.AttackInterval;
	internal override float SightRange => Data?.SightRange ?? base.SightRange;

	internal override float ModelOriginHeight => Renderer.LocalPosition.z;

	internal override void PlaySequenceSound( NpcAudio audio, int id, string options )
	{
		if ( id == 5009 )
		{
			var position = Renderer.GetAttachment( "attachment1" )?.Position ?? Renderer.WorldPosition;
			NpcAudio.Play( audio.Find( options ), position );
			return;
		}
		if ( id != 5008 ) return;
		// This event treats empty and nonnumeric model options as the default footstep.
		int.TryParse( options, out var step );
		var sample = step switch
		{
			0 or 3 => $"zombi/boss_footstep_{Game.Random.Int( 1, 2 )}.wav",
			1 or 2 => $"zombi/oberon/knife_walk{step}.wav",
			4 => "zombi/boss_footstep_1.wav",
			_ => null
		};
		if ( sample is not null ) NpcAudio.Play( audio.Find( sample ), Renderer.WorldPosition );
	}

	internal PlayerController UsePlayer( GameObject source )
	{
		var player = source?.GetComponentInParent<PlayerController>();
		return Health > 0 && player.IsValid() && WorldPosition.Distance( player.WorldPosition ) <= 160
			&& (Rpc.Caller is null || player.Network.Owner == Rpc.Caller) ? player : null;
	}

	protected override GameObject CreateCorpse()
	{
		// Quest models have a collision hull but no articulated physics or death animation.
		if ( DeathSequence is null && Renderer.Model?.Physics.Joints.Any() != true ) return null;
		return base.CreateCorpse();
	}

	internal override NpcCorpse AddCorpseComponent( GameObject go ) => DeathSequence?.Name == "death_start"
		? go.AddComponent<FallingCorpse>() : base.AddCorpseComponent( go );

	internal override StudioSequence SelectFlinch( IDamageable.DamageEvent damage )
	{
		if ( Action is not null ) return null;
		var hit = damage.DamageInfo;
		if ( HitStudioModel( hit ) && IsHeadHit( HitGroups( hit ) ) && Find( "head_flinch" ) is { } head ) return head;
		if ( base.SelectFlinch( damage ) is { } activity ) return activity;

		// Some Studio models name their reactions but leave the activity field empty.
		if ( !IsOnGround && Find( "gut_flinch_jump" ) is { } airborne ) return airborne;
		if ( Find( "Flinch_idle" ) is { } idle )
		{
			var gait = MovementSequence( Animation.MoveVelocity.Length );
			return (gait is null ? null : Find( $"Flinch_{gait.Name}" )) ?? idle;
		}
		return Find( "gut_flinch" ) ?? Find( "gut_flinch1" ) ?? Find( "flinch" ) ?? Find( "damage" );
	}

	internal override StudioSequence ChooseDeathSequence( ITagSet groups, Vector3 direction )
	{
		if ( Find( "death_start" ) is { } start && Find( "death_loop" ) is not null && Find( "death_end" ) is not null ) return start;
		if ( IsHeadHit( groups ) && Find( "death_head" ) is { } head ) return head;
		return base.ChooseDeathSequence( groups, direction ) ?? Find( "death1" ) ?? Find( "dead" ) ?? Find( "zbs_death" ) ?? Find( "death_end" )
			?? WeightedActivity( DieGutshot ) ?? WeightedActivity( DieHeadshot );
	}

	internal override void ConfigureSequences( ref StudioSequence idle, ref StudioSequence walk, ref StudioSequence run, ref StudioSequence attack )
	{
		idle = Find( Definition.IdleSequence ) ?? Find( "idle1" ) ?? Find( "idle" ) ?? Find( "zbs_idle" ) ?? Find( "idleA" ) ?? idle;
		// Nexon centers many Studio characters on the hull. s&box places the NPC origin at its feet.
		if ( idle is not null && Definition.Movement is NpcMovement.Ground or NpcMovement.Stationary )
			Renderer.LocalPosition = Vector3.Up * (Data.OriginHeight ?? -idle.Description.Min.z);
		if ( Data.Tint is { } tint ) Renderer.Tint = tint;
		if ( Definition.IdleSequence == "zbs_idle1" )
		{
			walk = Find( "zbs_walk" ) ?? walk;
			run = Find( "zbs_run" ) ?? run;
			attack ??= Find( "zbs_attack1" ) ?? Find( "zbs_attack_bite" ) ?? Find( "attack1" ) ?? Find( "smash" );
		}
		walk ??= Find( "walk" ) ?? Find( "walk1" ) ?? Find( "move" ) ?? Find( "zbs_walk" );
		run ??= Find( "run" ) ?? Find( "run1" ) ?? Find( "run2" ) ?? Find( "zbs_run" ) ?? walk;
		attack ??= Find( "attack" ) ?? Find( "shoot" ) ?? Find( "fire" ) ?? Find( "zbs_attack_justiceSwing" );
	}
}
