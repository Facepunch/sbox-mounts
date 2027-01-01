namespace IWEngine;

/// <summary>Where a map lets players climb. The games mark the sides of blocks that can't be seen for that, and nobody gets up anywhere else.</summary>
[Hide]
public sealed class ClimbMarks : Component
{
	/// <summary>Bits of what a side is like: one can get up on it, or over it.</summary>
	internal const uint Onto = 0x2000000, Over = 0x4000000;

	/// <param name="Around">The box around all of it.</param>
	internal sealed record Block( (Vector3 Normal, float Distance, uint Flags)[] Sides, BBox Around );

	internal Block[] Blocks { get; set; } = [];

	internal static bool IsMarked( uint flags ) => (flags & (Onto | Over)) != 0;

	/// <summary>The first marked side on a straight way ahead, for someone of some height.</summary>
	internal (Vector3 At, Vector3 Normal, bool Over)? Find( Vector3 from, Vector3 to, float high )
	{
		var way = BBox.FromPoints( [from, to, from + Vector3.Up * high] );
		(float Share, Vector3 Normal, uint Flags) first = (1, default, 0);
		foreach ( var block in Blocks )
		{
			if ( !block.Around.Overlaps( way ) ) continue;
			var (enter, leave, normal, flags) = (-1f, 1f, Vector3.Zero, 0u);
			foreach ( var side in block.Sides )
			{
				// Someone tall reaches further down to sides that look up, and the other way around
				float far = side.Distance - MathF.Min( 0, side.Normal.z * high );
				float start = Vector3.Dot( side.Normal, from ) - far, end = Vector3.Dot( side.Normal, to ) - far;
				if ( start > 0 && end > 0 )
				{
					leave = -1;
					break;
				}
				if ( start > 0 && start / (start - end) is var share && share > enter ) (enter, normal, flags) = (share, side.Normal, side.Flags);
				else if ( start <= 0 && end > 0 ) leave = MathF.Min( leave, start / (start - end) );
			}
			if ( enter >= 0 && enter < leave && enter < first.Share ) first = (enter, normal, flags);
		}
		return IsMarked( first.Flags ) ? (Vector3.Lerp( from, to, first.Share ), first.Normal, (first.Flags & Over) != 0) : null;
	}
}
