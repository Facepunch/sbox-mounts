using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public float WarnPeople { get; set; }
	[Property] public VoiceLine[] GetDownLines { get; set; }
	[Property] public bool HearsGetDown { get; set; }
	[Property] public float CrouchHeight { get; set; }
	[Property] public float CrouchRadius { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( OnCrouchChanged ) )] bool Crouching { get; set; }

	MountedPawn coveringShooter;

	bool ClearAllyShot( MountedPawn shooter )
	{
		if ( CrouchHeight <= 0 || ActiveSchedule is not (WanderSchedule or CombatEngageSchedule) || !Animation.IsGrounded ) return false;
		if ( opponent.IsValid() && opponent.GetComponent<BaseInventoryComponent>()?.ActiveItem is Weapons.Urethra ) return TrySideStep();
		coveringShooter = shooter;
		Crouching = true;
		return true;
	}

	void UpdateCoveringCrouch()
	{
		if ( coveringShooter.IsValid() && IsLiveTarget( coveringShooter.GameObject ) && IsLiveTarget( coveringShooter.opponent )
			&& ActiveSchedule is WanderSchedule or CombatEngageSchedule )
		{
			var line = new Line( coveringShooter.WorldPosition.WithZ( 0 ), coveringShooter.opponent.WorldPosition.WithZ( 0 ) );
			if ( line.SqrDistance( WorldPosition.WithZ( 0 ) ) <= CrouchRadius * CrouchRadius ) return;
		}
		SetCrouch( false );
	}

	void SetCrouch( bool crouch )
	{
		coveringShooter = null;
		Crouching = crouch;
	}

	void OnCrouchChanged( bool previous, bool crouched )
	{
		Renderer?.Animation.Parameters.TrySet( "crouching", crouched );
		if ( CrouchRadius <= 0 || CrouchHeight < 2 * CrouchRadius || GetComponent<CapsuleCollider>() is not { } hull
			|| GetComponent<NavMeshAgent>() is not { } agent ) return;
		float radius = crouched ? CrouchRadius : agent.Radius;
		float height = crouched ? CrouchHeight : agent.Height;
		hull.Radius = radius;
		hull.Start = Vector3.Up * radius;
		hull.End = Vector3.Up * (height - radius);
	}

	WarnPeopleSchedule WarnBystanders()
	{
		const float radius = 1000 * Units.InchesPerUnit;
		var origin = CollisionCenter;
		var center = origin + (opponent.WorldPosition - WorldPosition).Normal * radius;
		bool heard = false;
		var line = GetDownLines is { Length: > 0 } lines ? Game.Random.FromArray( lines ) : default;
		foreach ( var obj in Scene.FindInPhysics( new Sphere( center, radius ) ) )
		{
			if ( obj == GameObject || obj == opponent || !IsLiveTarget( obj ) ) continue;
			var npc = obj.GetComponent<BaseNpc>();
			var eye = npc?.EyePosition ?? obj.GetComponent<PlayerController>()?.EyeTransform.Position;
			if ( eye is not { } position ) continue;
			bool Obstructed( Vector3 end ) => Scene.Trace.Ray( position, end ).IgnoreGameObjectHierarchy( obj )
				.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "npc", "player" ).Run().Hit;
			if ( Obstructed( center ) || Obstructed( origin ) ) continue;
			heard = true;
			var listener = npc as MountedPawn;
			if ( listener is { HuntsSpeaker: true } ) listener.HearZombieSpeaker( GameObject );
			else if ( listener is { Animal: true } ) listener.HearAnimalSpeech( GameObject, getDown: true );
			else listener?.HearGetDown( this, line.Duration );
		}
		if ( !heard ) return null;
		var warning = GetSchedule<WarnPeopleSchedule>();
		warning.Target = opponent;
		warning.Line = line;
		return warning;
	}

	sealed class WarnPeopleSchedule : BaseSchedule
	{
		public GameObject Target;
		public VoiceLine Line;
		public override int Priority => SchedulePriorities.Combat;
		protected override bool ShouldCancel() => !IsLiveTarget( Target ) || ((MountedPawn)Npc).opponent != Target;
		protected override void OnStart()
		{
			Npc.Movement.Stop();
			if ( Line.Path is not null ) AddTask( new VoiceLineTask( Line ) );
			AddTask( new WaitTask( ((MountedPawn)Npc).CurrentPatience ) );
		}
	}

	bool HearGetDown( MountedPawn shooter, float speechTime = 0 )
	{
		if ( !HearsGetDown || Burning.IsValid() || ActiveSchedule is not WanderSchedule || observation is not null
			|| !Animation.IsGrounded ) return false;
		if ( HasViolentWeapon && !SameGang( shooter ) && shooter.opponent.GetComponent<PlayerController>().IsValid() && !shooter.Authority )
		{
			Confront( shooter.GameObject );
			return true;
		}

		var down = GetSchedule<GetDownSchedule>();
		down.Shooter = shooter.GameObject;
		down.Response = OrderResponse.Pending;
		down.SpeechTime = speechTime;
		observation = down;
		EndCurrentSchedule();
		return true;
	}

	enum OrderResponse { Pending, Duck, Defy, Fight, Flee, Laugh, Ignore }

	OrderResponse GetDownResponse( bool threatened )
	{
		if ( Game.Random.Float() < Rebel )
		{
			if ( !threatened ) return !PlayerIsFriend && Game.Random.Float() < Courage ? OrderResponse.Fight : OrderResponse.Defy;
			if ( Game.Random.Float() < 1 - Cowardice ) return OrderResponse.Defy;
		}
		if ( Courage <= (threatened ? 0.25f : 0.2f) && Game.Random.Float() < 1 - Courage ) return OrderResponse.Flee;
		if ( threatened ) return OrderResponse.Duck;
		return Game.Random.Float() < Talkative ? OrderResponse.Laugh : OrderResponse.Ignore;
	}

	sealed class GetDownSchedule : BaseSchedule
	{
		public GameObject Shooter;
		public OrderResponse Response;
		public float SpeechTime;
		public override int Priority => SchedulePriorities.Alert;
		protected override void OnStart()
		{
			Npc.Movement.Stop();
			Npc.Animation.SetLookTarget( Shooter );
			if ( SpeechTime > 0 ) AddTask( new WaitTask( SpeechTime ) );
			AddTask( new RespondTask( this ) );
		}

		sealed class RespondTask( GetDownSchedule order ) : BaseTask
		{
			protected override TaskResult OnUpdate()
			{
				var pawn = (MountedPawn)Npc;
				if ( !IsLiveTarget( order.Shooter ) ) return TaskResult.Success;
				var held = order.Shooter.GetComponent<BaseInventoryComponent>()?.ActiveItem as Weapons.Weapon;
				order.Response = pawn.GetDownResponse( held is not null && held.Threat.Rank > pawn.ViolenceTolerance );
				if ( order.Response == OrderResponse.Fight ) pawn.opponent = order.Shooter;
				else if ( order.Response == OrderResponse.Flee )
				{
					pawn.danger = order.Shooter;
					pawn.Vocalize( pawn.Screams );
				}
				else if ( order.Response == OrderResponse.Laugh )
				{
					if ( pawn.GestureReply( true ) is { } laugh ) order.AddTask( laugh );
				}
				else if ( order.Response == OrderResponse.Defy )
				{
					pawn.PlayGesture( Game.Random.Float() < 0.5f ? "s_angry" : "s_midfinger" );
					if ( pawn.InsultReplies.Defiant is { Length: > 0 } lines )
						order.AddTask( new VoiceLineTask( Game.Random.FromArray( lines ) ) );
				}
				else if ( order.Response == OrderResponse.Duck )
				{
					order.AddTask( new WaitTask( 1 - pawn.Reactivity + pawn.Rebel ) );
					order.AddTask( new StayDownTask( order ) );
				}
				return TaskResult.Success;
			}
		}

		protected override void OnEnd()
		{
			((MountedPawn)Npc).SetCrouch( false );
			Npc.Animation.ClearLookTarget();
		}

		sealed class StayDownTask( GetDownSchedule order ) : BaseTask
		{
			int looks;
			TimeUntil nextLook;
			protected override void OnStart()
			{
				var pawn = (MountedPawn)Npc;
				pawn.SetCrouch( true );
				nextLook = 3 - pawn.Reactivity - pawn.Rebel;
			}
			protected override TaskResult OnUpdate()
			{
				if ( nextLook > 0 ) return TaskResult.Running;
				var pawn = (MountedPawn)Npc;
				float roll = Game.Random.Float();
				if ( roll < 0.4f ) pawn.PlayGlance( roll < 0.2f ? 0 : 1, Game.Random.Float( 4f / 3, 2 ), Game.Random.Float( 0.3f, 0.8f ) );
				nextLook = 3 - pawn.Reactivity - pawn.Rebel;
				if ( ++looks <= 7 ) return TaskResult.Running;
				if ( pawn.HasViolentWeapon )
				{
					if ( IsLiveTarget( order.Shooter ) ) pawn.observation = pawn.Watch( order.Shooter.WorldPosition, order.Shooter );
				}
				else if ( IsLiveTarget( pawn.opponent ) && IsLiveTarget( order.Shooter ) ) pawn.danger = order.Shooter;
				else pawn.observation = pawn.EscapeNoise( pawn.WorldPosition, pawn.SafeDistance );
				return TaskResult.Success;
			}
		}
	}
}
