using System;

namespace Source1.Vtmb;

/// <summary>
/// A Vampire: The Masquerade - Bloodlines studio model (MDL version 2531). Unlike later Source
/// models, the vertex data is embedded in the MDL itself rather than a separate VVD.
/// </summary>
internal sealed partial class MdlFile
{
	private readonly Header _header;

	public Vector3 EyePosition => _header.EyePosition;
	public Vector3 IlluminationPosition => _header.IllumPosition;
	public Vector3 ViewMin => _header.ViewBbMin;
	public Vector3 ViewMax => _header.ViewBbMax;

	private readonly string[] _materialNames;
	private readonly string[] _materialPaths;
	private readonly short[] _defaultSkin;
	private readonly short[] _skinFamilies;
	private readonly int _skinFamilyCount;
	private readonly int _skinRefCount;

	private readonly StudioBodyPart[] _bodyParts;
	private readonly string[] _bodyPartNames;

	private readonly StudioModel[] _models;
	private readonly StudioMesh[] _meshes;
	private readonly StudioEyeball[] _eyeballs;
	private readonly StudioVertex[] _vertices;
	private readonly Vector4[] _tangents;

	private readonly StudioBone[] _bones;
	private readonly string[] _boneNames;
	private readonly string[] _boneSurfaceProperties;

	private readonly StudioAttachment[] _attachments;
	private readonly string[] _attachmentNames;

	private readonly string[] _flexNames;
	private readonly StudioFlex[] _flexes;
	private readonly StudioVertAnim[] _vertAnims;

	private readonly StudioMouth[] _mouths;
	private readonly StudioHitboxSet[] _hitboxSets;

	public string Name => _header.Name;
	public int Version => _header.Version;
	public int Checksum => _header.Checksum;
	public int NumTextures => _header.NumTextures;
	public int Flags => _header.Flags;
	public bool IsStaticProp => (Flags & StaticPropFlag) != 0;
	public Vector3 HullMin => _header.HullMin;
	public Vector3 HullMax => _header.HullMax;
	public string SurfaceProperty { get; }

	/// <summary>VTMB models carry no <c>$keyvalues</c> block.</summary>
	public IReadOnlyList<VmtNode> KeyValues => [];

	public int TotalVertices => _meshes.Sum( x => x.NumVertices );

	/// <summary>Every model's decoded vertices, in body part and model order.</summary>
	public ReadOnlyMemory<StudioVertex> Vertices => _vertices;

	/// <summary>The stored tangent for each entry of <see cref="Vertices"/>, or zero where none was stored.</summary>
	public ReadOnlyMemory<Vector4> Tangents => _tangents;

	public int BoneCount => _bones.Length;
	public StudioBone[] Bones => _bones;

	public int AttachmentCount => _attachments.Length;
	public IEnumerable<StudioAttachment> Attachments => _attachments;

	public IEnumerable<string> FlexNames => _flexNames;

	public int BodyPartCount => _bodyParts.Length;

	public int MouthCount => _mouths.Length;

	public int HitboxSetCount => _hitboxSets.Length;

	/// <summary>VTMB hitboxes have no names, so generated names are always stable.</summary>
	public bool HasAmbiguousHitboxNames => false;

	public StudioHitboxSet GetHitboxSet( int index ) => _hitboxSets[index];

	public StudioMouth GetMouth( int index )
	{
		if ( (uint)index >= _mouths.Length )
			throw new ArgumentOutOfRangeException( nameof( index ) );
		return _mouths[index];
	}

	public StudioBone GetBone( int index ) => _bones[index];

	public string GetBoneName( int index ) => _boneNames[index];

	public string GetBoneSurfaceProperty( int index ) => _boneSurfaceProperties[index];

	public string GetAttachmentName( int index ) => _attachmentNames[index];

	public string GetBodyPartName( int index ) => _bodyPartNames[index];

	public string GetModelName( int index ) => _models[index].Name;

	public StudioBodyPart GetBodyPart( int index ) => _bodyParts[index];

	public StudioModel GetModel( int bodyPartIndex, int index ) => _models[_bodyParts[bodyPartIndex].ModelIndex + index];

	public IReadOnlyList<StudioEyeball> Eyeballs => _eyeballs;

	public StudioEyeball GetEyeball( int bodyPartIndex, int modelIndex, int eyeIndex )
	{
		var model = GetModel( bodyPartIndex, modelIndex );
		if ( (uint)eyeIndex >= model.NumEyeBalls )
			throw new ArgumentOutOfRangeException( nameof( eyeIndex ) );
		return _eyeballs[model.EyeBallIndex + eyeIndex];
	}

	public StudioMesh GetMesh( int bodyPartIndex, int modelIndex, int meshIndex )
		=> _meshes[GetModel( bodyPartIndex, modelIndex ).MeshIndex + meshIndex];

	/// <summary>The first vertex of a mesh in <see cref="Vertices"/>.</summary>
	public int GetMeshVertexStart( int bodyPartIndex, int modelIndex, int meshIndex )
		=> GetModel( bodyPartIndex, modelIndex ).VertexIndex + GetMesh( bodyPartIndex, modelIndex, meshIndex ).VertexOffset;

	public StudioFlex GetMeshFlex( StudioMesh mesh, int flexIndex ) => _flexes[mesh.FlexIndex + flexIndex];

	private Dictionary<int, Vector4[]> _flexStages;

	/// <summary>
	/// The distinct target windows a descriptor's flexes use anywhere in the model, ordered by their
	/// start. More than one window makes the descriptor multistage: each window shapes a different
	/// part of the descriptor's weight range, as eyelids and several AUs do.
	/// </summary>
	public IReadOnlyList<Vector4> GetFlexStages( int flexDesc )
	{
		_flexStages ??= _flexes
			.GroupBy( flex => flex.FlexDesc )
			.ToDictionary( group => group.Key, group => group.Select( GetFlexWindow ).Distinct()
				.OrderBy( window => window.x ).ThenBy( window => window.y ).ToArray() );
		return _flexStages.TryGetValue( flexDesc, out var stages ) ? stages : [];
	}

	public static Vector4 GetFlexWindow( StudioFlex flex ) => new( flex.Target0, flex.Target1, flex.Target2, flex.Target3 );

	/// <summary>
	/// How much of a flex applies when its descriptor has weight <paramref name="weight"/>: a
	/// trapezoid rising from target 0 to target 1, flat to target 2 and falling to target 3.
	/// </summary>
	public static float GetFlexWeight( Vector4 window, float weight )
	{
		if ( weight <= window.x || weight >= window.w )
			return 0;
		if ( weight < window.y )
			return (weight - window.x) / (window.y - window.x);
		if ( weight > window.z )
			return (window.w - weight) / (window.w - window.z);
		return 1;
	}

	public ReadOnlySpan<StudioVertAnim> GetFlexVertAnims( StudioFlex flex ) => _vertAnims.AsSpan( flex.VertIndex, flex.NumVerts );

	public int MaterialCount => _materialNames.Length;
	public int MaterialPathCount => _materialPaths.Length;
	public int MaterialNameCount => _materialNames.Length;
	public int SkinFamilyCount => _skinFamilyCount;

	public string GetMaterialName( int index ) => _materialNames[index];

	internal int GetSkinMaterial( int meshMaterialIndex, int skinFamily )
	{
		if ( skinFamily < 0 || skinFamily >= Math.Max( 1, SkinFamilyCount ) )
			throw new ArgumentOutOfRangeException( nameof( skinFamily ) );
		if ( (uint)meshMaterialIndex >= (_defaultSkin.Length > 0 ? _skinRefCount : _header.NumTextures) )
			throw new ArgumentOutOfRangeException( nameof( meshMaterialIndex ) );
		return _defaultSkin.Length > 0 ? _skinFamilies[skinFamily * _skinRefCount + meshMaterialIndex] : meshMaterialIndex;
	}

	public string GetMaterialFullPath( int index, int pathIndex ) => GetMaterialFullPath( _materialNames[index], pathIndex );

	internal string GetMaterialFullPath( string name, int pathIndex )
	{
		if ( pathIndex < 0 || pathIndex >= _materialPaths.Length ) throw new ArgumentOutOfRangeException( nameof( pathIndex ) );

		var path = _materialPaths[pathIndex];
		var fullPath = path.Length == 0 ? name : $"{path.TrimEnd( '/' )}/{name}";
		if ( !fullPath.StartsWith( "materials/", StringComparison.OrdinalIgnoreCase ) ) fullPath = $"materials/{fullPath}";

		return fullPath;
	}

	private static bool IsFinite( Vector3 value ) => float.IsFinite( value.x ) && float.IsFinite( value.y ) && float.IsFinite( value.z );
}
