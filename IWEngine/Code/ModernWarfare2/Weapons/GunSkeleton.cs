using IWEngine.ModernWarfare2.Formats;

namespace IWEngine.ModernWarfare2;

/// <summary>
/// The bones of several models put together, such as arms and the gun in their hands. The game
/// keeps those apart, but its animations move all of them at once.
/// </summary>
sealed class GunSkeleton
{
	public readonly record struct Part( string Model, Transform Place, int[] Bones );

	readonly List<ZoneBone> _bones = [];
	readonly List<Part> _parts = [];

	public ZoneBone[] Bones => _bones.ToArray();
	public IReadOnlyList<Part> Parts => _parts;

	public int Find( string bone ) => _bones.FindIndex( x => x.Name.Equals( bone, StringComparison.OrdinalIgnoreCase ) );

	public Transform PlaceOf( string bone ) => Find( bone ) is >= 0 and var i ? _bones[i].Place() : global::Transform.Zero;

	/// <summary>Add a model's bones. Those that are there already are shared.</summary>
	/// <param name="onto">The bone to attach it to.</param>
	/// <param name="offset">Where it goes from there.</param>
	public GunSkeleton Add( string model, ZoneBone[] bones, string onto, Transform? offset = null )
	{
		var map = new int[bones.Length];
		var place = global::Transform.Zero;
		for ( int i = 0; i < bones.Length; i++ )
		{
			var bone = bones[i];
			// Some models have a single bone without a name, which s&box doesn't take
			if ( string.IsNullOrWhiteSpace( bone.Name ) ) bone = bone with { Name = $"{model}_{i}" };
			int shared = Find( bone.Name ), parent = bone.Parent < 0 ? _bones.Count == 0 ? -1 : Find( onto ) : map[bone.Parent];
			var moved = bone.Offset;
			if ( bone.Parent < 0 && _bones.Count > 0 && (Find( onto ) is >= 0 and var own ? own : shared) is >= 0 and var anchor )
			{
				var off = offset ?? global::Transform.Zero;
				place = _bones[anchor].Place().ToWorld( off ).ToWorld( bone.Place().ToLocal( global::Transform.Zero ) );
				moved = (moved.X + off.Position.x, moved.Y + off.Position.y, moved.Z + off.Position.z);
			}
			if ( shared >= 0 )
			{
				map[i] = shared;
				continue;
			}
			var at = place.ToWorld( bone.Place() );
			map[i] = _bones.Count;
			_bones.Add( new( bone.Name, parent, at.Rotation.x, at.Rotation.y, at.Rotation.z, at.Rotation.w, at.Position.x, at.Position.y, at.Position.z ) { Offset = moved } );
		}
		_parts.Add( new( model, place, map ) );
		return this;
	}

	/// <summary>Add only the bones of a model, for something that moves along with this but is drawn by itself.</summary>
	public void AddBones( ZoneBone[] bones, string onto )
	{
		Add( "", bones, onto );
		_parts.RemoveAt( _parts.Count - 1 );
	}

	/// <summary>Put the parts' geometry together, without what's attached to hidden bones.</summary>
	public ModelPiece[] Assemble( Func<string, (ZoneBone[] Bones, ModelPiece[] Pieces)> find, string[] hiddenBones )
	{
		var result = new List<ModelPiece>();
		foreach ( var part in _parts )
		{
			var (bones, pieces) = find( part.Model );
			var hidden = bones.Select( x => hiddenBones.Contains( x.Name, StringComparer.OrdinalIgnoreCase ) ).ToArray();
			result.AddRange( pieces.Select( x => x.Fit( part.Place, part.Bones, hidden ) ).Where( x => x is not null ) );
		}
		return result.ToArray();
	}
}
