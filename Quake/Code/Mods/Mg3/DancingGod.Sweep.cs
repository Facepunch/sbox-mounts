namespace Quake.Mods.Mg3;

public sealed partial class DancingGod
{
	[Property] public Model Bolt { get; set; }
	[Property] public string SweepStart { get; set; }
	[Property] public string SweepHit { get; set; }
	private readonly LightningBeam beam = new();
	private int special, sample = 51;
	private bool reversed;
	private Transform sweep;
	private TimeSince sweepAge;

	private void SpecialAttack()
	{
		int index = special++;
		if ( special >= System.Math.Min( phase + 1, 4 ) ) special = 0;
		switch ( phase, index )
		{
			case (1 or 4, 0):
			case (2, 2):
				StartBarrage();
				return;
			case (2, 0):
				SpawnEye( vortexSide );
				vortexSide = -vortexSide;
				return;
			case (4, 1):
				SpawnChasingEye();
				return;
			case (3, 0):
			case (4, 3):
				SpawnEye( 1 );
				SpawnEye( -1 );
				return;
			case (1 or 2, 1):
			case (3, 1 or 2 or 3):
			case (4, 2):
				break;
			default:
				return;
		}
		sweep = WorldTransform;
		sweepAge = 0;
		sample = 0;
		reversed = !reversed;
		if ( SweepStart is not null ) MapAudio.Play( SweepStart, sweep.Position );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || Health <= 0 ) return;
		if ( diamondDelay is { } delay && delay <= 0 )
		{
			diamondDelay = null;
			FireDiamonds();
		}
		UpdateBarrage();
		while ( sample <= 50 && sweepAge >= (sample + 1) * 0.025f )
		{
			float t = sample / 50f;
			float yaw = (180 * t * t - 60) * (reversed ? 1 : -1);
			var direction = (sweep.Rotation * Rotation.FromYaw( yaw )).Forward;
			var start = sweep.Position + direction * 130;
			var hit = Scene.Trace.Ray( start, sweep.Position + direction * 1000 ).IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( "trigger", "playerclip" ).UseHitboxes().Run();
			if ( hit.GameObject?.GetComponentInParent<IDamageable>() is { } target )
				target.OnDamage( new DamageInfo( 25, GameObject, GameObject ) { Origin = start, Position = hit.EndPosition, Tags = ["shock"] } );
			if ( sample % 2 == 0 ) ShowSweep( start, hit.EndPosition );
			if ( sample % 24 == 0 && SweepHit is not null ) MapAudio.Play( SweepHit, sweep.Position );
			sample++;
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void ShowSweep( Vector3 start, Vector3 end )
	{
		if ( !Application.IsHeadless ) beam.Show( Scene.SceneWorld, Bolt, start, end );
	}

	protected override void OnDisabled() => beam.Clear();
}
