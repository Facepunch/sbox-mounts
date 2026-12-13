using Sandbox.Animation;

namespace Quake.Mods.Mg3;

[Hide]
public sealed class DormantKnight : Component
{
	[Property] public DeathKnight Knight { get; set; }
	[Property] public bool SecondPose { get; set; }
	[Property] public string RiseSound { get; set; }
	[Sync( SyncFlags.FromHost )] private bool Rising { get; set; }
	[Sync( SyncFlags.FromHost )] private TimeSince Elapsed { get; set; }
	private GameObject activator;
	private bool pending;
	private TimeUntil retry;

	internal void SetDormant()
	{
		Knight.Enabled = false;
		GetComponent<Rigidbody>().MotionEnabled = false;
		GetComponent<BoxCollider>().Enabled = false;
		var renderer = Knight.Renderer;
		var sequence = SecondPose ? "deathb" : "death";
		renderer.Animation.Graph = Graph.Load( $"{renderer.Model.ResourcePath}/{sequence}.frames.ag" );
	}

	public void Activate( GameObject user )
	{
		if ( !Networking.IsHost || Rising || pending ) return;
		activator = user;
		pending = true;
	}

	protected override void OnUpdate()
	{
		if ( !Knight.IsValid() || Knight.Enabled ) return;
		var hull = GetComponent<BoxCollider>( true );
		if ( Networking.IsHost && pending && retry <= 0 )
		{
			var bounds = BBox.FromPositionAndSize( hull.Center, hull.Scale ).Grow( -0.1f );
			if ( Scene.Trace.Box( bounds, WorldPosition, WorldPosition ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run().StartedSolid )
				retry = 5;
			else
			{
				pending = false;
				hull.Enabled = true;
				Rising = true;
				Elapsed = 0;
				MapAudio.Play( RiseSound, WorldPosition );
			}
		}

		float frame = SecondPose ? 8 : 11;
		if ( Rising ) frame -= (float)Elapsed * 10;
		Knight.Renderer.Animation.Parameters.TrySet( "frame", System.MathF.Max( frame, 0 ) );
		if ( !Networking.IsHost || !Rising || Elapsed < (SecondPose ? 1.1f : 1.5f) ) return;
		GetComponent<Rigidbody>().MotionEnabled = true;
		Knight.Enabled = true;
		Knight.Wake( activator );
		Destroy();
	}
}
