using Sandbox;
using Sandbox.Mounting;
using UnrealEngine2.Postal2.Weapons;

namespace UnrealEngine2.Postal2.Npcs;

internal sealed class PawnBloodPrefab( string hit, string head, SplatSetup wall, SplatSetup floor, SplatSetup bodyImpact, string popped, float ratio, string drips, string limbDrips, string limbBurst, PawnFluidStream.Settings stream, string sound, PuddleSetup streamPool, PuddleSetup pool, float delay, float duration ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, "Body blood" ) { NetworkMode = NetworkMode.Never };
			var blood = root.AddComponent<PawnBlood>();
			blood.Hit = GameObject.GetPrefab( $"mount://{Host.Ident}/{hit}" );
			blood.Head = GameObject.GetPrefab( $"mount://{Host.Ident}/{head}" );
			blood.Popped = $"mount://{Host.Ident}/{popped}";
			blood.PoppedRatio = ratio;
			blood.Drips = $"mount://{Host.Ident}/{drips}";
			blood.LimbDrips = $"mount://{Host.Ident}/{limbDrips}";
			blood.LimbBurst = $"mount://{Host.Ident}/{limbBurst}";
			blood.BodyImpact = bodyImpact.Load( Host.Ident );
			blood.Wall = wall.Load( Host.Ident );
			blood.Floor = floor.Load( Host.Ident ) with { Scale = new( 0.2f, 0.6f ) };
			blood.Splash = GameObject.GetPrefab( $"mount://{Host.Ident}/{stream.Splash}" );
			blood.StreamSound = GameResource.Load<SoundEvent>( $"mount://{Host.Ident}/{sound}" );
			blood.StreamSamples = stream.Samples;
			blood.StreamInterval = stream.Interval;
			blood.StreamVariance = stream.Variance * Units.InchesPerUnit;
			blood.StreamPool = streamPool.Create( root, Host.Ident );
			blood.Feeder = pool.Create( root, Host.Ident );
			blood.Delay = delay;
			blood.Duration = duration;
		}
		return builder.Create();
	}
}
