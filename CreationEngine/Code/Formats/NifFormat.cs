namespace CreationEngine.Formats;

/// <summary>
/// What a game has in the blocks of its NIFs. A game that keeps some of it elsewhere, such as materials in files of
/// their own, reads that here as well.
/// </summary>
public abstract class NifFormat
{
	static readonly HashSet<string> CommonNodeTypes =
	[
		"NiNode", "BSFadeNode", "BSLeafAnimNode", "BSTreeNode", "BSMultiBoundNode", "BSOrderedNode", "BSValueNode",
		"BSBlastNode", "BSDamageStage", "BSDebrisNode", "BSRangeNode", "NiBillboardNode", "NiSwitchNode", "NiLODNode",
		"BSMasterParticleSystem", "BSFaceGenNiNode",
	];

	/// <summary>Blocks that shapes can be read from.</summary>
	public abstract HashSet<string> GeometryTypes { get; }

	/// <summary>Blocks that surfaces can be read from.</summary>
	public abstract HashSet<string> ShaderTypes { get; }

	/// <summary>Blocks that deform or move geometry.</summary>
	public abstract HashSet<string> MovingTypes { get; }

	/// <summary>Blocks that collision can be read from.</summary>
	public abstract HashSet<string> CollisionTypes { get; }

	/// <summary>Blocks of particles, whose surfaces aren't those of shapes.</summary>
	public abstract HashSet<string> ParticleTypes { get; }

	/// <summary>Blocks that start out as a NiNode does.</summary>
	public virtual HashSet<string> NodeTypes => CommonNodeTypes;

	/// <summary>The bone that moves whatever is attached to one that a skeleton doesn't have.</summary>
	public virtual string FallbackBone => null;

	/// <summary>Whether files with a stream version can be read.</summary>
	public abstract bool Supports( uint streamVersion );

	/// <summary>Skip the part of the header that's about how the file was made.</summary>
	public virtual void SkipExportInfo( ref NifReader reader, uint streamVersion )
	{
		for ( int i = 0; i < 3; i++ ) // author and export scripts
			reader.Skip( reader.Byte() );
	}

	/// <summary>Whether a block is a shape.</summary>
	/// <param name="type">The block's type.</param>
	/// <param name="skinned">Whether there's a skeleton for it to be attached to.</param>
	public virtual bool IsShape( string type, bool skinned ) => GeometryTypes.Contains( type );

	/// <summary>
	/// Read a shape, or give null if there's nothing to see.
	/// </summary>
	/// <param name="file">The file it's in.</param>
	/// <param name="type">Its block's type.</param>
	/// <param name="reader">Reads what comes after its NiAVObject.</param>
	/// <param name="skeleton">What to attach it to if it's skinned, or null to leave it as it is.</param>
	public abstract NifShape ReadShape( NifFile file, string type, ref NifReader reader, NifSkeleton skeleton );

	/// <summary>
	/// Read a shape's surface. Null if it's not one that can be drawn, such as the sky.
	/// </summary>
	public abstract SurfaceMaterial ReadMaterial( NifFile file, NifShape shape );

	/// <summary>
	/// Add a node's collision object.
	/// </summary>
	/// <param name="file">The file it's in.</param>
	/// <param name="index">Its block, which might not be one that's known.</param>
	/// <param name="node">Where its node is in the model.</param>
	/// <param name="ragdoll">Whether to read what's only for ragdolls, instead of what's for everything else.</param>
	/// <param name="collision">What to add it to.</param>
	public abstract void ReadCollision( NifFile file, int index, NifTransform node, bool ragdoll, NifCollision collision );

	/// <summary>
	/// What a controller on a material changes, or null if it's not known.
	/// </summary>
	/// <param name="type">The controller's block type.</param>
	/// <param name="variable">The number it has for what it changes.</param>
	public virtual NifChannel? ChannelOf( string type, int variable ) => null;
}
