using Marathon.Formats;

namespace Marathon;

/// <summary>
/// The UESC robots' faces. One game material draws both the eyes (texture v above 1) and a plane in
/// front of them that shows a glyph (v up to 1). What is lit, and in which colour, follows a number
/// the running game sets, the robot's state of mind:
///   0 calm: white eyes.  1 suspicious: the glyph, yellow.  2 and 3 fighting: red eyes.
/// Without power (<see cref="DxilMaterial.Power"/>) nothing is lit.
/// </summary>
internal sealed class RobotFace
{
	const uint Shader = 0x80A621B4, Mood = 0x6EE59C31;

	/// <summary>What the eyes and the plane are drawn with in a model; swapped for the ones below as the mood changes.</summary>
	public Material Eyes { get; private set; }
	public Material Plane { get; private set; }

	readonly Material[] lit = new Material[3];
	Material dark;

	public static bool Is( MarathonMount mount, uint material ) =>
		mount.ReadTag( material ) is { Length: > 0x2D8 } d && BitConverter.ToUInt32( d, 0x278 ) == Shader;

	/// <param name="mood">0 calm, 1 suspicious, 2 fighting, below 0 dead.</param>
	public Material For( Material original, int mood )
	{
		bool plane = original.Name == Plane.Name;
		if ( !plane && original.Name != Eyes.Name ) return null;
		return mood < 0 || plane != (mood == 1) ? dark : lit[Math.Min( mood, 2 )];
	}

	public static RobotFace Build( MarathonMount mount, uint hash )
	{
		var face = new RobotFace();
		var data = mount.ReadTag( hash );
		Material New( string what ) => Sandbox.Material.Create( $"marathon_face_{what}_{hash:x8}", MaterialBuilder.Shader );

		Material Glow( string what, int mood )
		{
			var c = new DxilMaterial( data, new() { [Mood] = mood } ).Constants;
			var m = New( what );
			m.Set( "Color", Texture.White );
			m.Set( "BaseColor", new Vector3( c[12], c[13], c[14] ) );
			m.Set( "BaseGlow", 1f );
			m.Set( "SurfaceLayout", 2f );
			return m;
		}

		Material Clear( string what )
		{
			var m = New( what );
			m.SetFeature( "F_BLENDED", 1 );
			m.Set( "Color", Texture.White );
			m.Set( "OpacityScale", 0f );
			m.Set( "OpacityOffset", 0f );
			return m;
		}

		face.lit[0] = face.Eyes = Glow( "eyes", 0 );
		face.lit[2] = Glow( "angry", 2 );
		face.dark = Clear( "dark" );
		face.Plane = Clear( "plane" );
		var glyph = MaterialBake.Of( mount, hash, GearModelLoader.MaterialTextures( mount, hash ), false, 0, new() { [Mood] = 1 } );
		face.lit[1] = glyph is null || glyph.Hidden ? face.dark : MaterialBuilder.Apply( mount, New( "glyph" ), glyph );
		return face;
	}
}
