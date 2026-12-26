namespace Source1.Vtmb;

[System.Runtime.InteropServices.StructLayout( System.Runtime.InteropServices.LayoutKind.Sequential )]
internal struct StudioVertex
{
	public StudioBoneWeight BoneWeights;
	public Vector3 Position;
	public Vector3 Normal;
	public float TexCoordX;
	public float TexCoordY;
}

/// <summary>
/// Up to four normalized influences. VTMB stores three weight bytes and four bone slots; the
/// fourth influence's weight is the remainder of 255.
/// </summary>
internal struct StudioBoneWeight
{
	public float Weight0;
	public float Weight1;
	public float Weight2;
	public float Weight3;
	public ushort Bone0;
	public ushort Bone1;
	public ushort Bone2;
	public ushort Bone3;
	public byte NumBones;

	public readonly ushort GetBone( int index ) => index switch { 0 => Bone0, 1 => Bone1, 2 => Bone2, _ => Bone3 };
	public readonly float GetWeight( int index ) => index switch { 0 => Weight0, 1 => Weight1, 2 => Weight2, _ => Weight3 };
}

internal sealed partial class MdlFile
{
	public const int Version2531 = 2531;
	public const int StaticPropFlag = 0x10;

	/// <summary>The v2531 header fields this mount reads. The on-disk header is 424 bytes.</summary>
	public struct Header
	{
		public int Version;
		public int Checksum;
		public string Name;
		public int Length;
		public Vector3 EyePosition;
		public Vector3 IllumPosition;
		public Vector3 HullMin;
		public Vector3 HullMax;
		public Vector3 ViewBbMin;
		public Vector3 ViewBbMax;
		public int Flags;
		public int NumBones;
		public int BoneIndex;
		public int NumHitBoxSets;
		public int HitBoxSetIndex;
		public int NumLocalAnims;
		public int LocalAnimIndex;
		public int NumLocalSeq;
		public int LocalSeqIndex;
		public int NumTextures;
		public int TextureIndex;
		public int NumCdTextures;
		public int CdTextureIndex;
		public int NumSkinRef;
		public int NumSkinFamilies;
		public int SkinIndex;
		public int NumBodyParts;
		public int BodyPartIndex;
		public int NumLocalAttachments;
		public int LocalAttachmentIndex;
		public int NumFlexDesc;
		public int FlexDescIndex;
		public int NumMouths;
		public int MouthIndex;
		public int SurfacePropIndex;
		public int NumIncludeModels;
		public int IncludeModelIndex;
		public int Contents;
	}

	public struct StudioBodyPart
	{
		public int NumModels;
		public int Base;
		/// <summary>Index of the body part's first model in <see cref="GetModel"/> order.</summary>
		public int ModelIndex;
	}

	public enum VertexListType
	{
		/// <summary>44-byte float vertex with up to four bone influences.</summary>
		Skinned = 0,
		/// <summary>12-byte vertex with 16-bit quantized position, rigidly bound to bone 0.</summary>
		Unskinned = 1,
		/// <summary>8-byte vertex with 8-bit quantized position, rigidly bound to bone 0.</summary>
		Compressed = 2,
	}

	public struct StudioModel
	{
		internal long RecordOffset;
		public string Name;
		public int NumMeshes;
		/// <summary>Index of the model's first mesh in the flattened mesh list.</summary>
		public int MeshIndex;
		public int NumVertices;
		/// <summary>Index of the model's first vertex in <see cref="Vertices"/>.</summary>
		public int VertexIndex;
		public VertexListType VertexType;
		public int NumEyeBalls;
		/// <summary>Index of the model's first eyeball in the flattened eyeball list.</summary>
		public int EyeBallIndex;
	}

	public struct StudioEyeball
	{
		public int Bone;
		public Vector3 Origin;
		public float ZOffset;
		public float Radius;
		public Vector3 Up;
		public Vector3 Forward;
		public float IrisScale;
		/// <summary>The three flex descriptors each lid blends (the rules' lowerer, neutral and raiser outputs).</summary>
		public int[] UpperFlexDesc;
		public int[] LowerFlexDesc;
		/// <summary>Linear offsets in eyeball units, one per blended descriptor; the lid angle is <c>asin(target / radius)</c>.</summary>
		public float[] UpperTarget;
		public float[] LowerTarget;
		/// <summary>The descriptors that carry the lid morphs, which the eye pass writes after the flex rules.</summary>
		public int UpperLidFlexDesc;
		public int LowerLidFlexDesc;
	}

	public struct StudioMesh
	{
		/// <summary>A skin reference, resolved to a texture through the skin family table.</summary>
		public int Material;
		public int ModelIndex;
		public int NumVertices;
		public int VertexOffset;
		public int NumFlexes;
		/// <summary>Index of the mesh's first flex in the flattened flex list.</summary>
		public int FlexIndex;
		/// <summary>1 marks an eyeball mesh; <see cref="MaterialParam"/> is then its eyeball.</summary>
		public int MaterialType;
		public int MaterialParam;
		public Vector3 Center;
	}

	public struct StudioBone
	{
		public int Parent;
		public Vector3 Position;
		/// <summary>The stored local bind quaternion; VTMB has no Euler bind rotation.</summary>
		public Rotation Quaternion;
		/// <summary>Scales an animated position sample into a delta on <see cref="Position"/>.</summary>
		public Vector3 PositionScale;
		/// <summary>Scales an animated quaternion sample into that quaternion component.</summary>
		public Vector4 RotationScale;
		public Matrix3x4 PoseToBone;
		public int Flags;
		public int ProcType;
		public int ProcIndex;
		public int PhysicsBone;
		public int Contents;
	}

	public struct Matrix3x4
	{
		public float M11, M12, M13, M14;
		public float M21, M22, M23, M24;
		public float M31, M32, M33, M34;
	}

	public struct StudioAttachment
	{
		public int Flags;
		public int LocalBone;
		public Matrix3x4 Local;
	}

	public struct StudioFlex
	{
		public int FlexDesc;
		public float Target0;
		public float Target1;
		public float Target2;
		public float Target3;
		public int NumVerts;
		/// <summary>Index of the flex's first decoded delta in the flattened vertex animation list.</summary>
		public int VertIndex;
	}

	/// <summary>A decoded VTMB flex delta in model space.</summary>
	public struct StudioVertAnim
	{
		public ushort Index;
		public Vector3 PositionDelta;
		public Vector3 NormalDelta;
	}

	public struct StudioMouth
	{
		public int Bone;
		public Vector3 Forward;
		public int FlexDesc;
	}

	public readonly record struct StudioHitbox( string Name, int Bone, int Group, Vector3 Min, Vector3 Max );
	public readonly record struct StudioHitboxSet( string Name, IReadOnlyList<StudioHitbox> Hitboxes );
}
