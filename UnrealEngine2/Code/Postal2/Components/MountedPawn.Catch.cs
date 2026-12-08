using Sandbox;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public float CatchChance { get; set; }
	[Property] public float CatchDuration { get; set; }
	GameObject caughtPickup, caughtModel;

	internal bool TryCatchProjectile( ModelRenderer projectile, GameObject pickup )
	{
		if ( CatchChance <= 0 || Health <= 0 || !Mouth.IsValid() || !pickup.IsValid() || !projectile.IsValid()
			|| caughtPickup.IsValid() || ActiveSchedule is FetchSchedule { Carrying: true } || Game.Random.Float() >= CatchChance ) return false;

		if ( ActiveSchedule is DogAttackSchedule attack ) quarry = attack.Target;
		if ( !pouncing ) EndCurrentSchedule();
		GetSchedule<CatchProjectileSchedule>().Delay = (pouncing ? 0 : CatchDuration) + Game.Random.Float();
		caughtPickup = pickup;
		caughtModel = new GameObject( Mouth, true, "Caught projectile" );
		const float angle = 16000 * (360f / 65536);
		caughtModel.LocalRotation = Rotation.From( 0, -angle, angle );
		caughtModel.WorldScale = projectile.WorldScale;
		var model = caughtModel.AddComponent<ModelRenderer>();
		model.Model = projectile.Model;
		for ( int i = 0; i < projectile.Materials.Count; i++ )
			if ( projectile.Materials.GetOverride( i ) is { } skin ) model.Materials.SetOverride( i, skin );
		caughtModel.NetworkSpawn();

		if ( !pouncing )
		{
			PlayGesture( "catch_projectile" );
			Vocalize( PounceSounds, interrupt: true );
			var toward = (projectile.WorldPosition - WorldPosition).WithZ( 0 ).Normal;
			Launch( toward * PounceSpeed );
		}
		return true;
	}

	void DropCaughtProjectile()
	{
		if ( !caughtPickup.IsValid() ) return;
		var at = caughtModel.IsValid() ? caughtModel.WorldTransform : WorldTransform;
		var item = caughtPickup.Clone( at.WithScale( 1 ) );
		caughtPickup = null;
		caughtModel?.Destroy();
		caughtModel = null;
		item.GetComponent<Rigidbody>().Velocity = Vector3.Down * (200 * Units.InchesPerUnit);
		item.NetworkSpawn();
	}

	sealed class CatchProjectileSchedule : BaseSchedule
	{
		public float Delay;
		public override int Priority => SchedulePriorities.Survival;
		protected override void OnStart() => AddTask( new WaitTask( Delay ) );
		protected override void OnEnd() => ((MountedPawn)Npc).DropCaughtProjectile();
	}
}
