using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public float BlockChance { get; set; }
	[Property] public float BlockTime { get; set; }
	[Property] public float BlockClipDuration { get; set; }
	TimeUntil blockingUntil;
	[Sync( SyncFlags.FromHost ), Change( nameof( OnGuardChanged ) )] bool Guarding { get; set; }
	void OnGuardChanged( bool previous, bool current ) => Renderer?.Animation.Parameters.TrySet( "s_block", current );

	// Unreal measures pawn locations from the center of their collision cylinder.
	internal Vector3 CollisionCenter => WorldPosition + Vector3.Up * (ContactHeight * 0.5f);

	bool FacesSwing( Vector3 position ) => WorldRotation.Forward.Dot( (position - WorldPosition).WithZ( 0 ).Normal ) > 0.05f;

	internal void NoticeSwing( GameObject attacker, Vector3 center, GameObject projectile = null )
	{
		if ( Health <= 0 || BlockChance <= 0 || attacker == GameObject || Crouching || Burning.IsValid()
			|| !IsLiveTarget( attacker ) || !FacesSwing( (projectile ?? attacker).WorldPosition ) || SameGang( attacker.GetComponent<MountedPawn>() )
			|| (PlayerIsFriend && attacker.GetComponent<PlayerController>().IsValid()) || ActiveSchedule is KickBodySchedule
			|| GetComponent<BaseNpcInventory>()?.ActiveItem is not Weapons.Weapon { CanBlockMelee: true, Violent: true }
			|| Game.Random.Float() >= BlockChance ) return;

		if ( projectile is null )
		{
			var sight = Scene.Trace.Ray( center, CollisionCenter ).IgnoreGameObjectHierarchy( attacker ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
			if ( sight.Hit || sight.StartedSolid ) return;
		}

		blockingUntil = System.MathF.Min( BlockClipDuration, Game.Random.Float( BlockTime, 2 * BlockTime ) );
		if ( ActiveSchedule is BlockMeleeSchedule ) return;

		opponent = attacker;
		GetSchedule<BlockMeleeSchedule>().Focus = projectile ?? attacker;
		EndCurrentSchedule();
	}

	internal bool BlocksMeleeFrom( Vector3 position ) => blockingUntil > 0 && FacesSwing( position );

	bool BlocksSwing( DamageInfo info ) => info.Tags.Has( "melee" ) && info.Attacker.IsValid() && BlocksMeleeFrom( info.Attacker.WorldPosition )
		&& info.Weapon?.GetComponent<Weapons.MeleeWeapon>() is { CanBeBlocked: true };

	sealed class BlockMeleeSchedule : BaseSchedule
	{
		public GameObject Focus;
		public override int Priority => SchedulePriorities.Survival;
		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			pawn.Guarding = true;
			Npc.Animation.SetLookTarget( Focus );
			AddTask( new HoldGuardTask( pawn.BlockClipDuration ) );
		}

		sealed class HoldGuardTask( float clipDuration ) : WaitTask( clipDuration )
		{
			protected override TaskResult OnUpdate() => ((MountedPawn)Npc).blockingUntil > 0 ? base.OnUpdate() : TaskResult.Success;
		}

		protected override void OnEnd()
		{
			var pawn = (MountedPawn)Npc;
			pawn.blockingUntil = 0;
			pawn.Guarding = false;
			Npc.Animation.ClearLookTarget();
			Focus = null;
		}
	}
}
