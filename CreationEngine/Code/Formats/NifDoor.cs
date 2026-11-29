namespace CreationEngine.Formats;

/// <summary>
/// A part of a door that moves.
/// </summary>
/// <param name="Node">The block of its node.</param>
/// <param name="Parent">The part that it's attached to, or -1.</param>
/// <param name="Opening">Where it is as the door opens, at even intervals.</param>
/// <param name="Closing">Where it is as the door closes, at even intervals.</param>
public sealed record NifDoorPart( int Node, int Parent, NifTransform[] Opening, NifTransform[] Closing );

/// <summary>
/// How a door opens and closes.
/// </summary>
public sealed class NifDoor
{
	const float FrameRate = 20;
	const string Sound = "Sound:";

	readonly HashSet<int> moving;

	/// <summary>The parts that move. Those that others are attached to come before them.</summary>
	public List<NifDoorPart> Parts { get; } = [];

	/// <summary>How long it takes to open and to close, in seconds.</summary>
	public float OpenTime { get; }
	public float CloseTime { get; }

	/// <summary>The names of what it sounds like, or null.</summary>
	public string OpenSound { get; }
	public string CloseSound { get; }

	NifDoor( NifFile file, NifSequence open, NifSequence close )
	{
		(OpenTime, CloseTime) = (open.Duration, close.Duration);
		(OpenSound, CloseSound) = (SoundOf( open ), SoundOf( close ));

		var opening = Interpolators( open );
		var closing = Interpolators( close );
		var names = opening.Keys.Union( closing.Keys, StringComparer.OrdinalIgnoreCase ).ToHashSet( StringComparer.OrdinalIgnoreCase );

		// Where each node is in the part it belongs to, along with that part.
		var nodes = new List<(int Part, NifTransform Transform)>();
		foreach ( var root in file.Roots )
			NifScene.VisitNodes( file, root, -1, Add );
		moving = Parts.Select( x => x.Node ).ToHashSet();

		int Add( NifNode node, int parent )
		{
			var (part, transform) = parent < 0 ? (-1, NifTransform.Identity) : nodes[parent];
			if ( names.Contains( node.Name ) )
			{
				Parts.Add( new NifDoorPart( node.Index, part, Sample( open, opening ), Sample( close, closing ) ) );
				nodes.Add( (Parts.Count - 1, NifTransform.Identity) );

				NifTransform[] Sample( NifSequence sequence, Dictionary<string, int> interpolators )
				{
					if ( !interpolators.TryGetValue( node.Name, out int interpolator ) )
						return [transform.Combine( node.Local )];

					var motion = new NifMotion( file, interpolator, node.Local );
					int count = Math.Max( (int)MathF.Ceiling( sequence.Duration * FrameRate ), 1 );
					return Enumerable.Range( 0, count + 1 ).Select( x => transform.Combine( motion.At( sequence.Start + (sequence.Stop - sequence.Start) * x / count ) ) ).ToArray();
				}
			}
			else
			{
				nodes.Add( (part, transform.Combine( node.Local )) );
			}
			return nodes.Count - 1;
		}
	}

	static Dictionary<string, int> Interpolators( NifSequence sequence ) =>
		sequence.Blocks.Where( x => x.Type == "NiTransformController" ).GroupBy( x => x.Node, StringComparer.OrdinalIgnoreCase )
			.ToDictionary( x => x.Key, x => x.First().Interpolator, StringComparer.OrdinalIgnoreCase );

	static string SoundOf( NifSequence sequence ) =>
		sequence.TextKeys.Select( x => x.Text ).FirstOrDefault( x => x.StartsWith( Sound, StringComparison.OrdinalIgnoreCase ) )?[Sound.Length..].Trim();

	/// <summary>Null if a file doesn't open and close.</summary>
	public static NifDoor Read( NifFile file )
	{
		var sequences = NifSequence.ReadAll( file ).ToArray();
		var open = Find( "Open" );
		var close = Find( "Close" );
		if ( open is null || close is null )
			return null;

		var door = new NifDoor( file, open, close );
		return door.Parts.Count > 0 ? door : null;

		NifSequence Find( string name ) => sequences.FirstOrDefault( x => x.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) );
	}

	/// <summary>
	/// What a part is made of.
	/// </summary>
	/// <param name="file">The door's file.</param>
	/// <param name="part">The part, or -1 for what doesn't move.</param>
	public NifScene OpenPart( NifFile file, int part ) => new( file, part < 0 ? file.Roots : [Parts[part].Node], moving );
}
