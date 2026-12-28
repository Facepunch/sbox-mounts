namespace Source1.Hl2;

[Title( "Companion Animator" )]
[Alias( "Source1.Hl2.CitizenAnimator" )]
public sealed class CompanionAnimator : NpcAnimator
{
	[Sync( SyncFlags.FromHost )] bool AlertIdle { get; set; }
	[Sync( SyncFlags.FromHost )] int Gait { get; set; }

	float _readiness;
	readonly float _decay = Game.Random.Float( 0.7f, 1.3f ) / 120f;

	protected override void OnUpdate()
	{
		if ( Networking.IsHost && Npc.IsValid() && Npc.Senses is { } senses )
		{
			_readiness = senses.VisibleHostiles.Count > 0 ? 1 : System.MathF.Max( 0, _readiness - _decay * Time.Delta );
			AlertIdle = _readiness is > 0.1f and <= 0.95f;
		}
		base.OnUpdate();
	}

	protected override int MovementStance( float speed, float walkSpeed, float runSpeed )
	{
		if ( !Networking.IsHost ) return Gait;

		// A reversal can pass through zero speed without ending the move.
		// Choose the gait from the command and let velocity control the stride.
		if ( Npc.Movement is { MoveTarget: not null } move && (move.IsMoving || speed > 10)
			&& GetComponent<NavMeshAgent>( true ) is { MaxSpeed: > 0 } agent )
			speed = agent.MaxSpeed;

		Gait = base.MovementStance( speed, walkSpeed, runSpeed );
		return Gait;
	}

	protected override string Standing( NpcActivities clips, bool aiming ) =>
		AlertIdle && clips.AlertIdle is not null ? clips.AlertIdle : base.Standing( clips, aiming );

	protected override NpcWeaponLayers ResolveWeaponLayers( Model model, ModelSequences sequences, BaseCombatWeapon weapon, Model worldModel, NpcWeaponLayers legs ) =>
		legs with { BlendMovement = true, Clips = ActTable.CompanionActivities( legs.Clips, sequences, weapon, GameObject.Id.GetHashCode() ) };
}
