using Sandbox.Navigation;
using Sandbox.Npcs.Layers;

namespace IWEngine;

// Getting over walls and down from ledges
public abstract partial class BotSoldier
{
	/// <summary>How wide a gap is that they jump over, and how deep they jump down.</summary>
	const float WidestJump = 72, DeepestDrop = 110, HighestClimb = 57;

	/// <summary>Let soldiers climb over things and jump down from them, which has to be known before it's worked out where they can walk.</summary>
	internal static void Connect( NavMesh ways ) =>
		(ways.GenerateLinks, ways.AgentMaxJumpHeight, ways.AgentMaxJumpDistance, ways.AgentMaxDrop) = (true, HighestClimb, WidestJump, DeepestDrop);

	/// <summary>What he does to get across, and then after the first half of that, each as the number of a pose and one more. 0 when he just walks.</summary>
	[Sync( SyncFlags.FromHost )] int Crosses { get; set; }
	[Sync( SyncFlags.FromHost )] int ThenCrosses { get; set; }
	[Sync( SyncFlags.FromHost )] float CrossTime { get; set; }
	int _crosses;
	float _crossed;

	bool IsCrossing => Crosses != 0;

	/// <summary>See whether he is on his way over something.</summary>
	void WatchCrossing()
	{
		if ( (Movement as NavigationLayer)?.LinkTraversal is not { } link )
		{
			Crosses = 0;
			return;
		}
		var way = (link.End - link.Start).WithZ( 0 );
		if ( way.Length > 1 )
		{
			Facing = Facing.LerpDegreesTo( way.EulerAngles.yaw, MathF.Min( 1, Time.Delta * 12 ) );
			Eyes = new( 0, Facing, 0 );
		}
		if ( IsCrossing ) return;
		Stance = Stance.Standing;
		Leans = 0;
		CrossTime = Math.Clamp( link.Duration, 0.1f, 3 );
		float top = TopBetween( link.Start, link.End ), up = top - link.Start.z;
		bool climbs = up >= PlayerMove.LeastLedge, over = climbs && top - link.End.z > 15, atOnce = Host?.Moves.Values.FirstOrDefault()?.Names.VaultsAtOnce == true;
		ThenCrosses = over && !atOnce ? (int)PlayerMove.OverPose( up ) + 1 : 0;
		Crosses = (int)(!climbs ? Pose.RunJump : over && atOnce ? PlayerMove.OverPose( up ) : PlayerMove.UpPose( up )) + 1;
	}

	/// <summary>How high the highest thing between two places is.</summary>
	float TopBetween( Vector3 from, Vector3 to )
	{
		const int Places = 8;
		float low = MathF.Min( from.z, to.z ), top = MathF.Max( from.z, to.z );
		for ( int i = 1; i < Places; i++ )
		{
			var at = Vector3.Lerp( from, to, i / (float)Places );
			var hit = Scene.Trace.Ray( at.WithZ( from.z + PlayerMove.MostLedge ), at.WithZ( low ) ).WithTag( "world" ).WithoutTags( "trigger" ).Run();
			if ( hit.Hit && !hit.StartedSolid ) top = MathF.Max( top, hit.HitPosition.z );
		}
		return top;
	}

	/// <summary>What that looks like at the moment.</summary>
	(Pose Pose, float Share)? TendCrossing()
	{
		if ( _crosses != Crosses ) (_crosses, _crossed) = (Crosses, 0);
		if ( !IsCrossing ) return null;
		_crossed += Time.Delta / MathF.Max( CrossTime, 0.1f );
		if ( ThenCrosses == 0 ) return ((Pose)(Crosses - 1), Math.Clamp( _crossed, 0, 1 ));
		return _crossed < 0.5f ? ((Pose)(Crosses - 1), _crossed * 2) : ((Pose)(ThenCrosses - 1), Math.Clamp( _crossed * 2 - 1, 0, 1 ));
	}
}
