namespace Quake.Mods.Hipnotic;

[Hide]
public sealed class Decoy : Component
{
	public readonly record struct Stop( Vector3 Position, float Wait );
	[Property] public FinaleView View { get; set; }
	[Sync( SyncFlags.FromHost )] private bool Walking { get; set; }
	private int index;
	private TimeUntil next;
	private float fallSpeed;

	protected override void OnFixedUpdate()
	{
		if ( !View.IsValid() ) return;
		if ( Networking.IsHost && index >= 0 && next <= 0 && View.Route is { } route && index < route.Length )
		{
			var stop = route[index];
			Walking = true;
			next = 0.1f;
			if ( CutsceneMovement.WalkTo( this, stop.Position, 12, ref fallSpeed ) )
			{
				index = index + 1 < route.Length ? index + 1 : View.LoopTo;
				Walking = stop.Wait <= 0 && index >= 0;
				next = System.MathF.Max( 0.1f, stop.Wait );
			}
		}
		var visual = GetComponent<SkinnedModelRenderer>();
		var graph = Walking ? View.Run : View.Idle;
		if ( visual.IsValid() && graph.IsValid() && visual.Animation.Graph != graph ) visual.Animation.Graph = graph;
	}
}

[Hide]
public sealed class DecoyTrigger : Component, Component.ITriggerListener
{
	[Property] public Doo OnEnter { get; set; }
	private bool used;

	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( !Networking.IsHost || used || !other.IsValid() || !other.GetComponent<Decoy>().IsValid() ) return;
		used = true;
		RunDoo( OnEnter, c => c.SetArgument( "user", other.GameObject ) );
		GameObject.Destroy();
	}
}
