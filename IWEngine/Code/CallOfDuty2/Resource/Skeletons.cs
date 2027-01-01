using IWEngine.CallOfDuty2.Formats;

namespace IWEngine.CallOfDuty2;

/// <summary>
/// The bones and surfaces of several models put together, such as arms and the gun in their hands or a soldier and his
/// helmet. The game keeps those apart, but its animations move all of them at once.
/// </summary>
sealed class Assembly
{
	readonly List<GameBone> _bones = [];
	readonly List<ModelPiece> _pieces = [];

	public GameBone[] Bones => _bones.ToArray();
	public ModelPiece[] Pieces => _pieces.ToArray();

	/// <param name="offsets">Where bones are that have no place of their own.</param>
	/// <param name="onto">The bone that holds it, or null when it has the same ones.</param>
	/// <param name="seen">Whether its surfaces are wanted, and not just its bones.</param>
	public Assembly Add( GameMount game, string model, Dictionary<string, Vec3> offsets = null, bool seen = true, string onto = null )
	{
		if ( game.ReadShape( model ) is not { } shape ) return this;
		var own = shape.Bones;
		if ( offsets is not null ) own = own.Select( x => offsets.TryGetValue( x.Name, out var at ) ? x with { Offset = x.Offset + at } : x ).ToArray();
		var map = new int[own.Length];
		int holder = onto is null ? 0 : Math.Max( 0, _bones.FindIndex( x => x.Name == onto ) );
		for ( int i = 0; i < own.Length; i++ )
		{
			var bone = own[i];
			map[i] = _bones.FindIndex( x => x.Name == bone.Name );
			if ( map[i] >= 0 )
			{
				// What it's put on knows better where that is
				own[i] = _bones[map[i]] with { Parent = bone.Parent };
				continue;
			}
			map[i] = _bones.Count;
			_bones.Add( bone with { Parent = bone.Parent < 0 ? (_bones.Count == 0 ? -1 : holder) : map[bone.Parent] } );
		}
		if ( !seen ) return this;
		// Its shape has to be where its bones are in the whole
		var spots = BoneSpot.Of( _bones );
		_pieces.AddRange( game.ReadPieces( shape, map.Select( x => spots[x] ).ToArray(), map ) );
		return this;
	}

	/// <summary>
	/// Animations put the bones of every face at the same places, but each head has its own. Moving them there without
	/// what they hold keeps its eyes from popping out.
	/// </summary>
	public Assembly SettleFace( GameBone[] rig )
	{
		int head = _bones.FindIndex( x => x.Name == "j_head" );
		for ( int i = 0; i < _bones.Count; i++ )
			if ( _bones[i].Parent == head && head >= 0 && Array.Find( rig, x => x.Name == _bones[i].Name ) is { } moved ) _bones[i] = _bones[i] with { Offset = moved.Offset };
		return this;
	}

	/// <summary>Where a bone is at rest, or nowhere special.</summary>
	public Transform PlaceOf( string bone ) => _bones.FindIndex( x => x.Name == bone ) is >= 0 and var i ? BoneSpot.Of( _bones )[i].ToTransform() : global::Transform.Zero;
}
