using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public float ShockThreshold { get; set; } = 1;
	[Property] public float ShockCycle { get; set; }
	[Property] public float DazedDuration { get; set; }
	[Property] public bool KeepsBaton { get; set; }
	[Property] public VoiceLine[] ShockLines { get; set; }
	[Property] public float ForwardFallDuration { get; set; }
	[Property] public string[] CowerSounds { get; set; }
	[Property] public float CowerDuration { get; set; }
	// Negative during the fall, positive while the cower clip is playing.
	[Sync( SyncFlags.FromHost ), Change( nameof( OnCowerRateChanged ) )] float CowerRate { get; set; }
	void OnCowerRateChanged( float before, float after ) => Renderer?.Animation.Parameters.TrySet( "shock_cower_rate", after );

	[Property] public GameObject ShockSteamPrefab { get; set; }
	[Property] public GameObject ShockSocket { get; set; }
	Weapons.Steam shockSteam;

	void RefreshShockSteam( Vector3 hit )
	{
		var point = ShockSocket.IsValid() ? ShockSocket.WorldPosition : hit;
		if ( !shockSteam.IsValid() || shockSteam.Finishing )
		{
			var parent = ShockSocket.IsValid() ? ShockSocket : GameObject;
			shockSteam = ShockSteamPrefab.Clone( new Transform( parent.WorldTransform.PointToLocal( point ) ), parent ).GetComponent<Weapons.Steam>();
			shockSteam.Refresh( point );
			shockSteam.GameObject.NetworkSpawn();
		}
		else shockSteam.Refresh( point );
	}

	[Property] public Weapons.PuddleFeeder BodyPuddle { get; set; }
	[Property] public float BodyFlowDelay { get; set; }
	[Property] public float BodyFlowDuration { get; set; }
	bool hasWetPants;
	float cowerCycles;
	bool repeatShock;
	GameObject shockSource;
	TimeUntil shockEnds;
	[Sync( SyncFlags.FromHost ), Change( nameof( OnShockedChanged ) )] bool Shocked { get; set; }
	void OnShockedChanged( bool before, bool after ) => Renderer?.Animation.Parameters.TrySet( "shocked", after );

	void ReceiveShock( GameObject source )
	{
		if ( CowerRate != 0 )
		{
			if ( CowerRate > 0 && cowerCycles < MaxHealth ) cowerCycles++;
			return;
		}
		if ( ShockCycle > 0 && shockSource.IsValid() )
		{
			repeatShock = true;
			return;
		}
		if ( !shockSource.IsValid() ) EndCurrentSchedule();
		shockSource = source;
		shockEnds = ShockCycle > 0 ? ShockCycle : 1;
		if ( ShockCycle > 0 )
		{
			GetComponent<CarriedAccessories>()?.Drop();
			var holdingBaton = KeepsBaton && GetComponent<BaseNpcInventory>()?.ActiveItem is Weapons.MeleeWeapon { IsBaton: true };
			if ( ShockThreshold == 1 && !holdingBaton ) TossWeapon();
			return;
		}
		if ( Cat.IsValid() ) PlayVoice( Cat.Hiss, false, interrupt: true );
		else if ( source != Hero ) quarry = source;
	}

	sealed class ShockedSchedule : BaseSchedule
	{
		public override int Priority => SchedulePriorities.Survival;
		public override bool Interruptible => false;

		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			pawn.Movement.Stop();
			pawn.GetComponent<Rigidbody>().Velocity = Vector3.Zero;
			pawn.Animation.ClearLookTarget();
			pawn.Shocked = true;
			AddTask( new WaitForShockTask( pawn, this, pawn.Health ) );
			if ( pawn.BiteDamage > 0 && pawn.Scene.NavMesh.GetRandomPoint( pawn.WorldPosition, 2048 * Units.InchesPerUnit ) is { } point )
				AddTask( new MoveToTask( point ) { Speed = pawn.Movement.RunSpeed } );
		}

		void Recover( MountedPawn pawn, float startHealth )
		{
			float loss = System.MathF.Max( 0, startHealth - pawn.Health );
			int breaths = (int)(loss / pawn.MaxHealth * 5);
			if ( pawn.Health <= pawn.MaxHealth * pawn.ShockThreshold )
			{
				if ( pawn.ForwardFallDuration <= 0 || pawn.CowerDuration <= 0 ) return;
				AddTask( new FallAndCowerTask( loss + 1 ) );
				breaths = 0;
			}
			AddTask( new ReplyTask( default, new( "s_stunned", pawn.DazedDuration ) ) );
			if ( pawn.Flashbang is { Pant: > 0 } response )
				for ( int i = 1; i < breaths; i++ )
					AddTask( new ReplyTask( default, new( "s_pant", response.Pant ) ) );
			AddTask( new AssessThrowerTask( pawn.shockSource, false ) );
		}

		sealed class FallAndCowerTask( float cycles ) : BaseTask
		{
			TimeUntil clipEnd;
			TimeSince? wetAge;
			protected override void OnStart()
			{
				var pawn = (MountedPawn)Npc;
				pawn.cowerCycles = cycles;
				pawn.CowerRate = -1;
				clipEnd = pawn.ForwardFallDuration;
			}

			protected override TaskResult OnUpdate()
			{
				var pawn = (MountedPawn)Npc;
				if ( wetAge is { } age && age >= pawn.BodyFlowDelay )
				{
					if ( age < pawn.BodyFlowDelay + pawn.BodyFlowDuration )
					{
						var origin = pawn.ShockSocket.WorldPosition;
						var height = Vector3.Up * (200 * Units.InchesPerUnit);
						var ground = pawn.Scene.Trace.Ray( origin + height, origin - height ).IgnoreGameObjectHierarchy( pawn.GameObject ).WithoutTags( "trigger" ).Run();
						pawn.BodyPuddle.Pour( ground, Vector3.Zero );
					}
					else
					{
						pawn.BodyPuddle.ReleasePuddle();
						wetAge = null;
					}
				}
				if ( clipEnd > 0 ) return TaskResult.Running;
				bool first = pawn.CowerRate < 0;
				if ( first ) pawn.Vocalize( pawn.CowerSounds, interrupt: true );
				if ( first && !pawn.hasWetPants && pawn.ShockSocket.IsValid() && pawn.BodyPuddle.IsValid() )
				{
					pawn.hasWetPants = true;
					wetAge = 0;
				}
				if ( !first && --pawn.cowerCycles <= 0 ) return TaskResult.Success;
				pawn.CowerRate = System.MathF.Min( 10, first ? pawn.cowerCycles : Game.Random.Float( pawn.cowerCycles ) + 0.5f );
				clipEnd = pawn.CowerDuration / pawn.CowerRate;
				return TaskResult.Running;
			}

			protected override void OnEnd()
			{
				var pawn = (MountedPawn)Npc;
				pawn.CowerRate = 0;
				if ( wetAge.HasValue ) pawn.BodyPuddle.ReleasePuddle();
			}
		}

		sealed class WaitForShockTask( MountedPawn pawn, ShockedSchedule schedule, float startHealth ) : BaseTask
		{
			TimeUntil nextVoice;

			protected override TaskResult OnUpdate()
			{
				if ( pawn.shockEnds <= 0 )
				{
					if ( !pawn.repeatShock )
					{
						if ( pawn.DazedDuration > 0 ) schedule.Recover( pawn, startHealth );
						return TaskResult.Success;
					}
					pawn.repeatShock = false;
					pawn.shockEnds = pawn.ShockCycle;
				}
				if ( pawn.ShockLines is { Length: > 0 } && nextVoice <= 0 )
				{
					var line = Game.Random.FromArray( pawn.ShockLines );
					pawn.PlayVoice( line.Path, false, interrupt: true );
					nextVoice = line.Duration;
				}
				return TaskResult.Running;
			}

			protected override void OnEnd()
			{
				pawn.Shocked = false;
				pawn.repeatShock = false;
				if ( pawn.Cat.IsValid() ) pawn.danger = pawn.shockSource;
				pawn.shockSource = null;
			}
		}
	}
}
