using System;
using System.Buffers.Binary;
using System.Text;

namespace Respawn;

/// <summary>
/// Complete 1:1 binary decoder for Apex Legends <c>efct</c> v38 particle systems (CParticleSystemDefinition).
/// Decodes the exact RPak v8 header (child GUIDs + compiled ptcu/ptcs materials), system constants,
/// and all 6 operator stages at <c>Cpu+392</c> (Stage 0 Initializers, Stage 1 Operators, Stage 2 Renderers,
/// Stage 3 Emitters, Stage 4 Forces, Stage 5 Constraints) with byte-exact parameter layouts matching <c>pcf_schema.inc</c>.
/// </summary>
internal static class ApexVfxParser
{
	public enum RenderKind
	{
		None,
		Sprites,
		Trail,
		Rope,
		Ribbon,
		Model,
		Light,
	}

	public enum EmitterKind
	{
		None,
		Continuous,
		Instantaneous,
		Noise,
		Distance,
		MaintainCount,
	}

	public readonly record struct ScalarKey( float Time, float Value );
	public readonly record struct VectorKey( float Time, Vector3 Value );

	public sealed class GraphScalarOp
	{
		public ScalarKey[] Keys = [];
		public bool Loop;
		public float GraphTime = 1f;
		public bool InLifespans = true;
		public int OutputField = 3; // 3=Radius, 4=Roll, 7=Alpha, 12=Yaw, 16=AlphaAlt
		public int OutputOp;        // 0=Set, 1=Multiply, 2=Add
		public float OutputMin;
		public float OutputMax = 1f;

		public float Evaluate( float age, float lifetime )
		{
			if ( Keys.Length == 0 ) return OutputMax;
			var t = InLifespans ? (lifetime > 1e-4f ? age / lifetime : 0f) : age;
			if ( GraphTime > 1e-4f ) t /= GraphTime;
			t = Loop ? (t - MathF.Floor( t )) : Math.Clamp( t, 0f, 1f );
			if ( t <= Keys[0].Time ) return MathX.Lerp( OutputMin, OutputMax, Keys[0].Value );
			for ( var i = 1; i < Keys.Length; i++ )
			{
				if ( t <= Keys[i].Time )
				{
					var dt = Keys[i].Time - Keys[i - 1].Time;
					var f = dt > 1e-5f ? (t - Keys[i - 1].Time) / dt : 1f;
					var v = MathX.Lerp( Keys[i - 1].Value, Keys[i].Value, Math.Clamp( f, 0f, 1f ) );
					return MathX.Lerp( OutputMin, OutputMax, v );
				}
			}
			return MathX.Lerp( OutputMin, OutputMax, Keys[^1].Value );
		}
	}

	public sealed class GraphVectorOp
	{
		public VectorKey[] Keys = [];
		public bool Loop;
		public float GraphTime = 1f;
		public bool InLifespans = true;
		public int OutputField = 6; // 6=Color
		public int OutputOp;
		public Vector3 OutputMin = Vector3.Zero;
		public Vector3 OutputMax = Vector3.One;

		public Vector3 Evaluate( float age, float lifetime )
		{
			if ( Keys.Length == 0 ) return OutputMax;
			var t = InLifespans ? (lifetime > 1e-4f ? age / lifetime : 0f) : age;
			if ( GraphTime > 1e-4f ) t /= GraphTime;
			t = Loop ? (t - MathF.Floor( t )) : Math.Clamp( t, 0f, 1f );
			var raw = Keys[^1].Value;
			if ( t <= Keys[0].Time ) raw = Keys[0].Value;
			else
			{
				for ( var i = 1; i < Keys.Length; i++ )
				{
					if ( t <= Keys[i].Time )
					{
						var dt = Keys[i].Time - Keys[i - 1].Time;
						var f = dt > 1e-5f ? (t - Keys[i - 1].Time) / dt : 1f;
						raw = Vector3.Lerp( Keys[i - 1].Value, Keys[i].Value, Math.Clamp( f, 0f, 1f ) );
						break;
					}
				}
			}
			return new Vector3(
				MathX.Lerp( OutputMin.x, OutputMax.x, raw.x ),
				MathX.Lerp( OutputMin.y, OutputMax.y, raw.y ),
				MathX.Lerp( OutputMin.z, OutputMax.z, raw.z ) );
		}
	}

	public sealed class RadiusScaleOp
	{
		public float StartTime;
		public float EndTime = 1f;
		public float StartScale = 1f;
		public float EndScale = 1f;
		public bool EaseInOut;
		public float Bias = 0.5f;
	}

	public sealed class ColorFadeOp
	{
		public Color TargetColor = Color.White;
		public float StartTime;
		public float EndTime = 1f;
		public bool EaseInOut = true;
	}

	public sealed class AlphaFadeDecayOp
	{
		public float StartAlpha = 1f;
		public float EndAlpha;
		public float StartFadeIn;
		public float EndFadeIn = 0.5f;
		public float StartFadeOut = 0.5f;
		public float EndFadeOut = 1f;
	}

	public sealed class OscillateScalarOp
	{
		public int Field = 7;
		public float RateMin, RateMax;
		public float FreqMin = 1f, FreqMax = 1f;
		public bool Proportional = true;
		public float StartMin, StartMax;
		public float EndMin = 1f, EndMax = 1f;
		public float Multiplier = 2f;
		public float Phase = 0.5f;
	}

	public sealed class RemapScalarOp
	{
		public int InputField = 8; // 8=Age
		public float InputMin;
		public float InputMax = 1f;
		public int OutputField = 16; // 3=Radius, 7=Alpha, 16=AlphaAlt
		public float OutputMin;
		public float OutputMax = 1f;
		public bool AbsInput;
		public bool ScaleInitial;
	}

	public sealed class RemapDistOp
	{
		public bool ToCamera; // true=S1:116 camera, false=S1:117 CP
		public float DistMin;
		public float DistMax = 500f;
		public int OutputField = 16;
		public float OutputMin = 1f;
		public float OutputMax;
		public int StartCp;
		public bool ScaleInitial;
		public bool ScaleCurrent;
		public bool ActiveRange;
	}

	public sealed class CountRemapOp
	{
		public int FieldInput;
		public int FieldOutput = 3;
		public int InputMin;
		public int InputMax = 8;
		public float OutputMin;
		public float OutputMax = 1f;
		public bool ScaleInitial;
		public bool ActiveRange;
		public bool FromEnd;
	}

	public sealed class SetCpPositionsOp
	{
		public int Cp1 = -1, Cp1Parent = -1;
		public Vector3 Cp1Pos;
		public int Cp2 = -1, Cp2Parent = -1;
		public Vector3 Cp2Pos;
		public int Cp3 = -1, Cp3Parent = -1;
		public Vector3 Cp3Pos;
		public int Cp4 = -1, Cp4Parent = -1;
		public Vector3 Cp4Pos;
		public bool UseWorldLocation;
		public int HeadLocation;
	}

	public sealed class MaintainPathOp
	{
		public float MaxDistance;
		public float Bulge;
		public int StartCp;
		public int EndCp = 1;
		public int BulgeControl;
		public float MidPoint = 0.5f;
		public float NumToAssign = 8f;
		public bool Loop;
		public float CohesionStrength = 1f;
		public bool UseParticleCount;
	}

	public sealed class RotateAroundAxisOp
	{
		public Vector3 Axis = Vector3.Up;
		public float RotRateDeg;
		public int Cp;
		public bool LocalSpace;
	}

	public sealed class RemapCpVectorOp
	{
		public float StartTime = -1f;
		public float EndTime = -1f;
		public int CpInput = 1;
		public Vector3 InputMin;
		public Vector3 InputMax = Vector3.One;
		public int OutputField = 6;
		public Vector3 OutputMin;
		public Vector3 OutputMax = Vector3.One;
		public bool ScaleInitial;
		public bool ScaleCurrent;
		public bool Offset;
		public int LocalSpaceCp = -1;
	}

	public sealed class PercentageBetweenCpsOp
	{
		public float InputMin;
		public float InputMax = 1f;
		public int OutputField = 3;
		public float OutputMin;
		public float OutputMax = 1f;
		public int StartCp;
		public int EndCp = 1;
		public bool ScaleInitial;
		public bool ScaleCurrent;
		public bool ActiveRange;
		public bool RadialCheck;
	}

	public sealed class LerpEndCapScalarOp
	{
		public float LerpTime = 0.25f;
		public int OutputField = 7;
		public float OutputValue;
	}

	public sealed class LerpScalarOp
	{
		public float StartTime;
		public float EndTime = 1f;
		public int OutputField = 3;
		public float OutputValue = 1f;
	}

	public sealed class RemapCpScalarOp
	{
		public float StartTime = -1f;
		public float EndTime = -1f;
		public int CpInput = 1;
		public float InputMin;
		public float InputMax = 1f;
		public int CpField; // 0=X, 1=Y, 2=Z
		public int OutputField = 7;
		public float OutputMin;
		public float OutputMax = 1f;
		public bool ScaleInitial;
		public bool ScaleCurrent;
	}

	public sealed class ModelRendererDef
	{
		public string ModelPath;
		public Angles LocalAngles;
		public bool OrientZToNormal;
		public bool AttachToCp0;
		public int Skin;
		public bool UseAnimation;
		public float AnimRate = 1f;
		public string SequenceName = "";
	}

	public sealed class ParticleMaterialInfo
	{
		public Texture Sprite;
		public Texture Ramp;
		public Texture AlbedoMultiply;
		public Texture RefractNormal;
		public bool Additive;
		public bool Refract;
		public bool AlphaFromLuma;
		public bool MultiplyAlpha;
		public float Overbright = 1f;
		public Vector3 Tint = Vector3.One;
		public float Opacity = 1f;
		public int SpriteCols = 1;
		public int SpriteRows = 1;
		public int SpriteFrames = 1;
		public float AdditiveBlendWeight;
		public float DepthFeatherScale;
		public float AlphaErosion;
		public float AlphaTestRef;
		public Vector4 Uv1RotScale = new( 1f, 0f, 0f, 1f );
		public Vector4 Uv1Translate;
		public Vector4 Uv2RotScale = new( 1f, 0f, 0f, 1f );
		public Vector4 Uv2Translate;
		public Vector4 AlphaEdgeFade = new( 0f, 1f, 1f, 0f );
		public Vector4 AlphaDistFade = new( 0f, 1f, 0f, 0f );
	}

	public sealed class ApexVfxNode
	{
		public string Name = "";
		public ulong Guid;
		public int MaxParticles = 16;
		public int InitialParticles;
		public Vector3 BoundsMin = new( -64 );
		public Vector3 BoundsMax = new( 64 );
		public float ConstantLifespan = 1f;
		public float ConstantRadius = 8f;
		public Color ConstantColor = Color.White;
		public float MaxDrawDistance = 12000f;
		public string MaterialName = "";

		// Compiled particle material (ptcu / ptcs — CBufSpriteCard & CBufRefractStatic)
		public Texture SpriteTexture;
		public Texture RampTexture;
		public Texture AlbedoMultiplyTexture;
		public Texture RefractNormalTexture;
		public int SpriteCols = 1;
		public int SpriteRows = 1;
		public int SpriteFrames = 1;
		public bool IsAdditive;
		public bool IsRefract;
		public bool AlphaFromLuma;
		public bool MultiplyAlpha;
		public float Overbright = 1f;
		public Vector3 MaterialTint = Vector3.One;
		public float MaterialOpacity = 1f;
		public float AdditiveBlendWeight;
		public float DepthFeatherScale;
		public float AlphaErosion;
		public float AlphaTestRef;
		public Vector4 Uv1RotScale = new( 1f, 0f, 0f, 1f );
		public Vector4 Uv1Translate;
		public Vector4 Uv2RotScale = new( 1f, 0f, 0f, 1f );
		public Vector4 Uv2Translate;
		public Vector4 AlphaEdgeFade = new( 0f, 1f, 1f, 0f );
		public Vector4 AlphaDistFade = new( 0f, 1f, 0f, 0f );

		// Stage 2: Renderers
		public RenderKind RenderKind = RenderKind.None;
		public int SpriteOrientationType; // 0=billboard, 2=flat/aligned
		public float AnimRate;
		public bool AnimFitLifetime;
		public bool AnimUseFps;
		public bool FlipU, FlipV;
		public bool PostAlpha;
		public float TrailMaxLength = 200f;
		public float TrailMinLength;
		public float TrailLengthFadeInTime;
		public bool TrailConstrainRadius;
		public bool TrailDecoupleVel;
		public bool TrailReverseVel;
		public float RopeTexelSize = 4f;
		public float RopeScrollRate;
		public float RopeTexOffset;
		public int RopeSubdivCount = 1;
		public bool RopeScaleByParticleDist;
		public bool RopeExtendToOrigin;
		public int RibbonCpStart;
		public int RibbonCpEnd = 1;
		public float SpriteAlphaErosion;
		public List<ModelRendererDef> Models = [];
		public bool HasLight;
		public float LightRadiusScale = 1f;
		public float LightIntensity = 1f;

		// Stage 3: Emitters
		public EmitterKind EmitterKind = EmitterKind.None;
		public bool AlsoEmitInitialBurst;
		public float EmitStartTime;
		public float EmitDuration; // 0 = infinite
		public float EmitRate = 10f;
		public float EmitRateMax = 10f;
		public int EmitBurstMin = 1;
		public int EmitBurstMax = 1;
		public float EmitDistance = 16f;
		public int MaintainCount;
		public int EmitScaleCp = -1;
		public int EmitScaleCpField;

		// Stage 0: Initializers
		public bool HasSeqRange;
		public int SeqMin, SeqMax;
		public float SeqLifeFramerate;
		public bool HasYawRange;
		public float YawInitial, YawMin, YawMax;
		public bool PosPath;
		public bool PosPathRandom;
		public int PathStartCp, PathEndCp = 1;
		public int PathBulgeControl;
		public float PathBulge;
		public float PathMidPoint = 0.5f;
		public float PathCount = 8f;
		public bool PathLoop;
		public bool PathReversed;
		public List<CountRemapOp> CountRemaps = [];
		public List<RemapCpVectorOp> InitCpVectorRemaps = [];
		public float InheritVelScale;
		public bool HasRadiusRange;
		public float RadiusMin = 8f, RadiusMax = 8f, RadiusExp = 1f;
		public bool HasLifeRange;
		public float LifeMin = 1f, LifeMax = 1f, LifeExp = 1f;
		public bool HasColorRange;
		public Color ColorMin = Color.White, ColorMax = Color.White;
		public bool HasAlphaRange;
		public float AlphaMin = 1f, AlphaMax = 1f, AlphaExp = 1f;
		public bool HasRotationRange;
		public float RotInitial, RotMin, RotMax;
		public bool HasRotSpeedRange;
		public float RotSpeedMin, RotSpeedMax;
		public bool HasTrailLength;
		public float TrailLenMin = 0.1f, TrailLenMax = 0.1f;

		// Position initializers
		public bool PosSphere;
		public float SphereMin, SphereMax;
		public Vector3 SphereBias = Vector3.One;
		public float SphereSpeedMin, SphereSpeedMax;
		public Vector3 SphereLocalVelMin, SphereLocalVelMax;

		public bool PosRing;
		public float RingRadius, RingThickness;
		public float RingSpeedMin, RingSpeedMax;
		public float RingYaw, RingPitch, RingRoll;
		public bool RingEven;
		public float RingEvenCount = -1f;
		public float RingAngleMin = -1f, RingAngleMax = -1f;

		public bool PosBox;
		public Vector3 BoxMin, BoxMax;
		public bool BoxLocal;

		public bool PosOffset;
		public Vector3 OffsetMin, OffsetMax;
		public bool OffsetLocal;

		public bool HasVelRandom;
		public float VelSpeedMin, VelSpeedMax;
		public Vector3 VelLocalMin, VelLocalMax;

		public bool HasVelNoise;
		public float VelNoiseMin, VelNoiseMax;

		// Stage 1: Operators
		public bool LifespanDecay = true;
		public bool MovementBasic;
		public Vector3 Gravity;
		public float Drag;
		public bool LockToCp;
		public int LockCp;
		public bool LockRot;
		public float AlphaFadeInSimple = -1f;
		public float AlphaFadeOutSimple = -1f;
		public AlphaFadeDecayOp AlphaFadeDecay;
		public float SpinRollDeg;
		public float SpinYawDeg;
		public List<RadiusScaleOp> RadiusScales = [];
		public List<ColorFadeOp> ColorFades = [];
		public List<GraphScalarOp> GraphScalars = [];
		public List<GraphVectorOp> GraphVectors = [];
		public List<OscillateScalarOp> Oscillators = [];
		public List<RemapScalarOp> ScalarRemaps = [];
		public List<RemapDistOp> DistRemaps = [];
		public List<LerpScalarOp> LerpScalars = [];
		public List<RemapCpScalarOp> CpScalarRemaps = [];
		public List<RemapCpVectorOp> CpVectorRemaps = [];
		public List<PercentageBetweenCpsOp> PctBetweenCps = [];
		public List<LerpEndCapScalarOp> EndCapLerps = [];
		public List<SetCpPositionsOp> SetCpPositions = [];
		public MaintainPathOp MaintainPath;
		public List<RotateAroundAxisOp> RotateAroundAxes = [];

		// Stage 4: Forces
		public bool HasTwist;
		public float TwistForce;
		public Vector3 TwistAxis = Vector3.Up;
		public bool TwistLocal;
		public bool HasRandomForce;
		public Vector3 RandomForceMin, RandomForceMax;
		public bool HasWindForce;
		public float WindScale;
		public float WindMaxSpeed = 120f;
		public bool HasTurbulence;
		public float TurbulenceScale;
		public bool HasPullForce;
		public float PullForce;
		public float PullFalloff;
		public bool HasVortexForce;
		public float VortexSpeed;
		public float VortexVertical;

		// Stage 5: Constraints
		public bool HasConstrainDist;
		public float ConstrainDistMin;
		public float ConstrainDistMax = 256f;
		public bool HasConstrainBox;
		public Vector3 ConstrainBoxMin, ConstrainBoxMax;

		// Children
		public List<ApexVfxNode> Children = [];

		public bool HasAnyRenderable()
		{
			if ( RenderKind != RenderKind.None || Models.Count > 0 || HasLight )
				return true;
			foreach ( var c in Children )
				if ( c.HasAnyRenderable() ) return true;
			return false;
		}
	}

	private static float RF( ReadOnlySpan<byte> b, int o, float def = 0f )
	{
		if ( o < 0 || o + 4 > b.Length ) return def;
		var f = BinaryPrimitives.ReadSingleLittleEndian( b[o..] );
		return float.IsFinite( f ) && MathF.Abs( f ) <= 1e6f ? f : def;
	}

	private static int RI( ReadOnlySpan<byte> b, int o, int def = 0 ) =>
		o >= 0 && o + 4 <= b.Length ? BinaryPrimitives.ReadInt32LittleEndian( b[o..] ) : def;

	private static Vector3 RV( ReadOnlySpan<byte> b, int o, Vector3 def = default ) =>
		o >= 0 && o + 12 <= b.Length
			? new Vector3( RF( b, o, def.x ), RF( b, o + 4, def.y ), RF( b, o + 8, def.z ) )
			: def;

	private static Color RColor32( ReadOnlySpan<byte> b, int o )
	{
		if ( o < 0 || o + 4 > b.Length ) return Color.White;
		return new Color( b[o] / 255f, b[o + 1] / 255f, b[o + 2] / 255f, b[o + 3] / 255f );
	}

	private static string ReadAsciiZ( ReadOnlySpan<byte> b, int maxLen )
	{
		var len = Math.Min( b.Length, maxLen );
		var zero = b[..len].IndexOf( (byte)0 );
		if ( zero <= 0 ) return "";
		return Encoding.ASCII.GetString( b[..zero] );
	}

	public static ApexVfxNode ParseNode(
		ApexAssets assets, RPakFile pak, RPakFile.Asset efct, ulong guid,
		Func<ulong, (int Pak, RPakFile.Asset Asset)?> lookupAsset,
		Func<int, RPakFile> getPak,
		Func<ulong, ParticleMaterialInfo> resolveParticleMat,
		HashSet<ulong> visited, int depth )
	{
		if ( depth > 8 || !visited.Add( guid ) || efct.HeaderSize < 24 )
			return null;

		var node = new ApexVfxNode { Guid = guid };
		var hdr = pak.Read( efct.Header, 24 );
		var childCnt = BinaryPrimitives.ReadUInt32LittleEndian( hdr[16..] );
		var matCnt = BinaryPrimitives.ReadUInt32LittleEndian( hdr[20..] );

		var cpuAvail = efct.Cpu.IsValid ? pak.PageSize( efct.Cpu.Index ) - efct.Cpu.Offset : 0;
		if ( cpuAvail >= 164 )
		{
			var namePtr = pak.ReadPointer( efct.Cpu, 0 );
			if ( namePtr.IsValid )
				node.Name = pak.ReadString( namePtr ) ?? "";

			var cpu = pak.Read( efct.Cpu, Math.Min( cpuAvail, 496 ) );
			node.MaxParticles = Math.Clamp( (int)BinaryPrimitives.ReadUInt32LittleEndian( cpu[40..] ), 1, 256 );
			node.InitialParticles = Math.Clamp( (int)BinaryPrimitives.ReadUInt32LittleEndian( cpu[44..] ), 0, node.MaxParticles );

			var bMin = RV( cpu, 48, new Vector3( -64 ) );
			var bMax = RV( cpu, 60, new Vector3( 64 ) );
			if ( bMax.x < bMin.x ) (bMin.x, bMax.x) = (bMax.x, bMin.x);
			if ( bMax.y < bMin.y ) (bMin.y, bMax.y) = (bMax.y, bMin.y);
			if ( bMax.z < bMin.z ) (bMin.z, bMax.z) = (bMax.z, bMin.z);
			node.BoundsMin = bMin;
			node.BoundsMax = bMax;

			var life = RF( cpu, 80, 1f );
			node.ConstantLifespan = life > 0.01f && life <= 600f ? life : 1f;
			var rad = RF( cpu, 84, 8f );
			node.ConstantRadius = rad > 0.01f && rad <= 4096f ? rad : 8f;
			var cc = RColor32( cpu, 88 );
			if ( cc.r + cc.g + cc.b + cc.a > 0.01f )
				node.ConstantColor = cc;
			var drawDist = RF( cpu, 160, 12000f );
			if ( drawDist >= 64f && drawDist <= 200000f )
				node.MaxDrawDistance = drawDist;

			if ( cpu.Length >= 272 )
			{
				var matNamePtr = pak.ReadPointer( efct.Cpu, 264 );
				if ( matNamePtr.IsValid )
					node.MaterialName = pak.ReadString( matNamePtr ) ?? "";
			}

			// Parse ALL 6 EFCT v38 operator stages at Cpu+392 (16 bytes each: PagePtr list + uint32 count + uint32 cap)
			if ( cpu.Length >= 488 )
			{
				for ( var st = 0; st < 6; st++ )
				{
					var stOfs = 392 + st * 16;
					var count = BinaryPrimitives.ReadUInt32LittleEndian( cpu[(stOfs + 8)..] );
					if ( count == 0 || count > 128 ) continue;
					var listPtr = pak.ReadPointer( efct.Cpu, stOfs );
					if ( !listPtr.IsValid || pak.PageSize( listPtr.Index ) - listPtr.Offset < (int)count * 8 ) continue;

					for ( var oi = 0; oi < (int)count; oi++ )
					{
						var opPtr = pak.ReadPointer( listPtr, oi * 8 );
						if ( !opPtr.IsValid ) continue;
						var opAvail = pak.PageSize( opPtr.Index ) - opPtr.Offset;
						if ( opAvail < 16 ) continue;
						var opHdr = pak.Read( opPtr, 16 );
						var opType = BinaryPrimitives.ReadUInt16LittleEndian( opHdr );
						var opSize = BinaryPrimitives.ReadUInt16LittleEndian( opHdr[2..] );
						var opStart = BinaryPrimitives.ReadUInt16LittleEndian( opHdr[8..] );
						if ( opStart == 0 ) opStart = (ushort)(st == 0 ? 144 : st == 2 ? 192 : 128);
						if ( opStart + opSize > opAvail ) continue;
						var p = opSize > 0 ? pak.Read( opPtr, opStart + opSize )[opStart..] : ReadOnlySpan<byte>.Empty;

						DecodeOperator( node, st, opType, p );
					}
				}
			}
		}

		// Resolve compiled ptcu/ptcs particle material from Header+8
		if ( matCnt > 0 && matCnt <= 16 )
		{
			var matPtr = pak.ReadPointer( efct.Header, 8 );
			if ( matPtr.IsValid && pak.PageSize( matPtr.Index ) - matPtr.Offset >= (int)matCnt * 8 )
			{
				var matBytes = pak.Read( matPtr, (int)matCnt * 8 );
				for ( var i = 0; i < (int)matCnt; i++ )
				{
					var mg = BinaryPrimitives.ReadUInt64LittleEndian( matBytes[(i * 8)..] );
					if ( mg == 0 ) continue;
					if ( resolveParticleMat( mg ) is { } pm )
					{
						node.SpriteTexture = pm.Sprite;
						node.RampTexture = pm.Ramp;
						node.AlbedoMultiplyTexture = pm.AlbedoMultiply;
						node.RefractNormalTexture = pm.RefractNormal;
						node.SpriteCols = pm.SpriteCols;
						node.SpriteRows = pm.SpriteRows;
						node.SpriteFrames = pm.SpriteFrames;
						node.IsAdditive = pm.Additive;
						node.IsRefract = pm.Refract;
						node.AlphaFromLuma = pm.AlphaFromLuma;
						node.MultiplyAlpha = pm.MultiplyAlpha;
						node.Overbright = pm.Overbright;
						node.MaterialTint = pm.Tint;
						node.MaterialOpacity = pm.Opacity;
						node.AdditiveBlendWeight = pm.AdditiveBlendWeight;
						node.DepthFeatherScale = pm.DepthFeatherScale;
						node.AlphaErosion = pm.AlphaErosion;
						node.AlphaTestRef = pm.AlphaTestRef;
						node.Uv1RotScale = pm.Uv1RotScale;
						node.Uv1Translate = pm.Uv1Translate;
						node.Uv2RotScale = pm.Uv2RotScale;
						node.Uv2Translate = pm.Uv2Translate;
						node.AlphaEdgeFade = pm.AlphaEdgeFade;
						node.AlphaDistFade = pm.AlphaDistFade;
						break;
					}
				}
			}
		}

		// Recursively parse child systems from Header+0
		if ( childCnt > 0 && childCnt <= 64 )
		{
			var childPtr = pak.ReadPointer( efct.Header, 0 );
			if ( childPtr.IsValid && pak.PageSize( childPtr.Index ) - childPtr.Offset >= (int)childCnt * 8 )
			{
				var childBytes = pak.Read( childPtr, (int)childCnt * 8 );
				for ( var i = 0; i < (int)childCnt; i++ )
				{
					var cg = BinaryPrimitives.ReadUInt64LittleEndian( childBytes[(i * 8)..] );
					if ( cg == 0 ) continue;
					if ( lookupAsset( cg ) is { } childEntry )
					{
						var childNode = ParseNode( assets, getPak( childEntry.Pak ), childEntry.Asset, cg, lookupAsset, getPak, resolveParticleMat, visited, depth + 1 );
						if ( childNode is not null )
							node.Children.Add( childNode );
					}
				}
			}
		}

		return node;
	}

	private static void DecodeOperator( ApexVfxNode node, int stage, ushort opType, ReadOnlySpan<byte> p )
	{
		switch ( stage )
		{
			case 0: // INITIALIZERS
				switch ( opType )
				{
					case 99 when p.Length >= 12: // Radius Random
						node.HasRadiusRange = true;
						node.RadiusMin = MathF.Max( 0.05f, RF( p, 0, node.ConstantRadius ) );
						node.RadiusMax = MathF.Max( node.RadiusMin, RF( p, 4, node.RadiusMin ) );
						node.RadiusExp = Math.Clamp( RF( p, 8, 1f ), 0.1f, 8f );
						break;
					case 50 when p.Length >= 12: // Lifetime Random
						node.HasLifeRange = true;
						node.LifeMin = Math.Clamp( RF( p, 0, node.ConstantLifespan ), 0.03f, 60f );
						node.LifeMax = Math.Clamp( MathF.Max( node.LifeMin, RF( p, 4, node.LifeMin ) ), 0.03f, 60f );
						node.LifeExp = Math.Clamp( RF( p, 8, 1f ), 0.1f, 8f );
						break;
					case 48 when p.Length >= 24: // Lifetime Random Wind (used by all *_wind dust/smoke/steam!)
						node.HasLifeRange = true;
						node.LifeMin = Math.Clamp( RF( p, 12, node.ConstantLifespan ), 0.05f, 60f );
						node.LifeMax = Math.Clamp( MathF.Max( node.LifeMin, RF( p, 16, node.LifeMin ) ), 0.05f, 60f );
						node.LifeExp = Math.Clamp( RF( p, 20, 1f ), 0.1f, 8f );
						break;
					case 14 when p.Length >= 32: // Color Random
					case 13 when p.Length >= 32: // Color Lit Per Particle
					{
						var c1 = RColor32( p, 24 );
						var c2 = RColor32( p, 28 );
						if ( c1.r + c1.g + c1.b > 0.01f || c2.r + c2.g + c2.b > 0.01f )
						{
							node.HasColorRange = true;
							node.ColorMin = c1.WithAlpha( 1f );
							node.ColorMax = c2.WithAlpha( 1f );
						}
						break;
					}
					case 6 when p.Length >= 8: // Alpha Random
						node.HasAlphaRange = true;
						node.AlphaMin = Math.Clamp( RI( p, 0, 255 ) / 255f, 0f, 1f );
						node.AlphaMax = Math.Clamp( RI( p, 4, 255 ) / 255f, 0f, 1f );
						node.AlphaExp = p.Length >= 20 ? Math.Clamp( RF( p, 16, 1f ), 0.1f, 8f ) : 1f;
						break;
					case 151 when p.Length >= 12: // Rotation Random
						node.HasRotationRange = true;
						node.RotMin = RF( p, 0 );
						node.RotMax = RF( p, 4, 360f );
						node.RotInitial = RF( p, 8 );
						break;
					case 152 when p.Length >= 12: // Rotation Speed Random (v5/v38)
					case 153 when p.Length >= 8:  // Rotation Speed Random (v38 32B variant)
						node.HasRotSpeedRange = true;
						node.RotSpeedMin = RF( p, 0 );
						node.RotSpeedMax = RF( p, 4 );
						break;
					case 95 when p.Length >= 84: // Position Within Sphere Random
						node.PosSphere = true;
						node.SphereMin = MathF.Max( 0f, RF( p, 0 ) );
						node.SphereMax = MathF.Max( node.SphereMin, RF( p, 4 ) );
						node.SphereBias = RV( p, 8, Vector3.One );
						node.SphereSpeedMin = RF( p, 40 );
						node.SphereSpeedMax = RF( p, 44 );
						node.SphereLocalVelMin = RV( p, 60 );
						node.SphereLocalVelMax = RV( p, 72 );
						break;
					case 84 when p.Length >= 60: // Position Along Ring
						node.PosRing = true;
						node.RingRadius = MathF.Max( 0f, RF( p, 4 ) );
						node.RingThickness = MathF.Max( 0f, RF( p, 8 ) );
						node.RingSpeedMin = RF( p, 12 );
						node.RingSpeedMax = RF( p, 16 );
						node.RingYaw = RF( p, 20 );
						node.RingRoll = RF( p, 24 );
						node.RingPitch = RF( p, 28 );
						node.RingEven = p[32] != 0;
						node.RingEvenCount = RF( p, 36, -1f );
						node.RingAngleMin = RF( p, 52, -1f );
						node.RingAngleMax = RF( p, 56, -1f );
						break;
					case 91 when p.Length >= 29: // Position Within Box Random
						node.PosBox = true;
						node.BoxMin = RV( p, 0 );
						node.BoxMax = RV( p, 12 );
						node.BoxLocal = p[28] != 0;
						break;
					case 89 when p.Length >= 29: // Position Modify Offset Random (accumulate if multiple!)
						if ( node.PosOffset )
						{
							node.OffsetMin += RV( p, 0 );
							node.OffsetMax += RV( p, 12 );
						}
						else
						{
							node.PosOffset = true;
							node.OffsetMin = RV( p, 0 );
							node.OffsetMax = RV( p, 12 );
							node.OffsetLocal = p[28] != 0;
						}
						break;
					case 123 when p.Length >= 24: // C_INIT_CreationNoise (44B — radius/alpha/roll noise init!)
					{
						var fieldOut = RI( p, 0, -1 );
						var outMin = RF( p, 12, 0f );
						var outMax = RF( p, 16, outMin );
						if ( outMax < outMin ) (outMin, outMax) = (outMax, outMin);
						if ( fieldOut == 3 && !node.HasRadiusRange && outMax > 0.01f )
						{
							node.HasRadiusRange = true;
							node.RadiusMin = MathF.Max( 0.05f, outMin );
							node.RadiusMax = MathF.Max( node.RadiusMin, outMax );
							node.RadiusExp = 1f;
						}
						else if ( fieldOut == 7 && !node.HasAlphaRange )
						{
							node.HasAlphaRange = true;
							node.AlphaMin = Math.Clamp( outMin, 0f, 1f );
							node.AlphaMax = Math.Clamp( outMax, node.AlphaMin, 1f );
						}
						break;
					}
					case 190 when p.Length >= 36: // Velocity Random
						node.HasVelRandom = true;
						node.VelSpeedMin = RF( p, 4 );
						node.VelSpeedMax = RF( p, 8 );
						node.VelLocalMin = RV( p, 12 );
						node.VelLocalMax = RV( p, 24 );
						break;
					case 189 when p.Length >= 56: // Velocity Noise (wind-swept dust/smoke/sand)
					{
						var v0 = RF( p, 40 );
						var v1 = RF( p, 52, v0 );
						if ( MathF.Abs( v0 ) > 0.1f || MathF.Abs( v1 ) > 0.1f )
						{
							node.HasVelNoise = true;
							node.VelNoiseMin = MathF.Min( v0, v1 );
							node.VelNoiseMax = MathF.Max( v0, v1 );
						}
						break;
					}
					case 181 when p.Length >= 8: // Trail Length Random
						node.HasTrailLength = true;
						node.TrailLenMin = Math.Clamp( RF( p, 0, 0.1f ), 0.01f, 10f );
						node.TrailLenMax = Math.Clamp( RF( p, 4, node.TrailLenMin ), node.TrailLenMin, 10f );
						break;
					case 160 when p.Length >= 8: // Sequence Random (8,788 uses!)
						node.HasSeqRange = true;
						node.SeqMin = Math.Max( 0, RI( p, 0, 0 ) );
						node.SeqMax = Math.Max( node.SeqMin, RI( p, 4, node.SeqMin ) );
						break;
					case 157 when p.Length >= 12: // Rotation Yaw Random (847 uses!)
						node.HasYawRange = true;
						node.YawMin = RF( p, 0 );
						node.YawMax = RF( p, 4, 360f );
						node.YawInitial = RF( p, 8 );
						break;
					case 82 when p.Length >= 24: // Position Along Path Random (421 uses)
						node.PosPath = true;
						node.PosPathRandom = true;
						node.PathStartCp = Math.Clamp( RI( p, 4, 0 ), 0, 16 );
						node.PathEndCp = Math.Clamp( RI( p, 8, 1 ), 0, 16 );
						node.PathBulgeControl = RI( p, 12, 0 );
						node.PathBulge = RF( p, 16, 0f );
						node.PathMidPoint = Math.Clamp( RF( p, 20, 0.5f ), 0f, 1f );
						break;
					case 83 when p.Length >= 28: // Position Sequential Along Path (1,298 uses)
						node.PosPath = true;
						node.PosPathRandom = false;
						node.PathStartCp = Math.Clamp( RI( p, 0, 0 ), 0, 16 );
						node.PathEndCp = Math.Clamp( RI( p, 4, 1 ), 0, 16 );
						node.PathBulgeControl = RI( p, 8, 0 );
						node.PathBulge = RF( p, 12, 0f );
						node.PathMidPoint = Math.Clamp( RF( p, 16, 0.5f ), 0f, 1f );
						node.PathCount = Math.Clamp( RF( p, 24, 8f ), 2f, 128f );
						node.PathLoop = p.Length > 29 && p[29] != 0;
						node.PathReversed = p.Length > 32 && p[32] != 0;
						break;
					case 109 when p.Length >= 64: // Initializer Remap Control Point to Vector (639 uses)
						node.InitCpVectorRemaps.Add( new RemapCpVectorOp
						{
							CpInput = Math.Clamp( RI( p, 0, 1 ), 0, 16 ),
							OutputField = RI( p, 4, 6 ),
							InputMin = RV( p, 8, Vector3.Zero ),
							InputMax = RV( p, 20, Vector3.One ),
							OutputMin = RV( p, 32, Vector3.Zero ),
							OutputMax = RV( p, 44, Vector3.One ),
							StartTime = RF( p, 56, -1f ),
							EndTime = RF( p, 60, -1f ),
							ScaleInitial = p.Length > 64 && p[64] != 0,
							Offset = p.Length > 65 && p[65] != 0,
							LocalSpaceCp = p.Length >= 72 ? RI( p, 68, -1 ) : -1,
						} );
						break;
					case 125 when p.Length >= 24: // Remap Particle Count to Scalar (1,631 uses)
						node.CountRemaps.Add( new CountRemapOp
						{
							FieldInput = RI( p, 0, 0 ),
							FieldOutput = RI( p, 4, 3 ),
							InputMin = Math.Clamp( RI( p, 8, 0 ), 0, 256 ),
							InputMax = Math.Clamp( RI( p, 12, 8 ), 1, 256 ),
							OutputMin = RF( p, 16, 0f ),
							OutputMax = RF( p, 20, 1f ),
							ScaleInitial = p.Length > 24 && p[24] != 0,
							ActiveRange = p.Length > 25 && p[25] != 0,
							FromEnd = p.Length > 26 && p[26] != 0,
						} );
						break;
					case 156 when p.Length >= 4: // Sequence Lifetime (3,641 uses)
						node.SeqLifeFramerate = Math.Clamp( RF( p, 0, 30f ), 0.1f, 240f );
						break;
					case 188 when p.Length >= 8: // Velocity Inherit from Control Point (626 uses!)
						node.InheritVelScale = Math.Clamp( RF( p, 4, 0f ), -2f, 2f );
						break;
				}
				break;

			case 1: // OPERATORS
				switch ( opType )
				{
					case 41: // Lifespan Decay
						node.LifespanDecay = true;
						break;
					case 55 when p.Length >= 16: // Movement Basic
						node.MovementBasic = true;
						node.Gravity = RV( p, 0 );
						node.Drag = Math.Clamp( RF( p, 12 ), 0f, 10f );
						break;
					case 52 when p.Length >= 4: // Simple Position Lock to Control Point
						node.LockToCp = true;
						node.LockCp = Math.Clamp( RI( p, 0, 0 ), 0, 16 );
						break;
					case 59: // Movement Lock to Control Point
						node.LockToCp = true;
						if ( p.Length >= 4 ) node.LockCp = Math.Clamp( RI( p, 0, 0 ), 0, 16 );
						if ( p.Length > 32 ) node.LockRot = p[32] != 0;
						break;
					case 3 when p.Length >= 4: // Alpha Fade In Simple
						node.AlphaFadeInSimple = Math.Clamp( RF( p, 0, 0.25f ), 0f, 1f );
						break;
					case 5 when p.Length >= 4: // Alpha Fade Out Simple
						node.AlphaFadeOutSimple = Math.Clamp( RF( p, 0, 0.25f ), 0f, 1f );
						break;
					case 2 when p.Length >= 8: // Alpha Fade In Random
						node.AlphaFadeInSimple = Math.Clamp( (RF( p, 0, 0.2f ) + RF( p, 4, 0.2f )) * 0.5f, 0f, 1f );
						break;
					case 4 when p.Length >= 8: // Alpha Fade Out Random
						node.AlphaFadeOutSimple = Math.Clamp( (RF( p, 0, 0.2f ) + RF( p, 4, 0.2f )) * 0.5f, 0f, 1f );
						break;
					case 0 when p.Length >= 24: // Alpha Fade and Decay
						node.AlphaFadeDecay = new AlphaFadeDecayOp
						{
							StartAlpha = Math.Clamp( RF( p, 0, 1f ), 0f, 1f ),
							EndAlpha = Math.Clamp( RF( p, 4, 0f ), 0f, 1f ),
							StartFadeIn = Math.Clamp( RF( p, 8, 0f ), 0f, 1f ),
							EndFadeIn = Math.Clamp( RF( p, 12, 0.5f ), 0f, 1f ),
							StartFadeOut = Math.Clamp( RF( p, 16, 0.5f ), 0f, 1f ),
							EndFadeOut = Math.Clamp( RF( p, 20, 1f ), 0f, 1f ),
						};
						break;
					case 100 when p.Length >= 16: // Radius Scale
						node.RadiusScales.Add( new RadiusScaleOp
						{
							StartTime = Math.Clamp( RF( p, 0, 0f ), 0f, 1f ),
							EndTime = Math.Clamp( RF( p, 4, 1f ), 0f, 1f ),
							StartScale = Math.Clamp( RF( p, 8, 1f ), 0f, 64f ),
							EndScale = Math.Clamp( RF( p, 12, 1f ), 0f, 64f ),
							EaseInOut = p.Length > 16 && p[16] != 0,
							Bias = p.Length >= 24 ? RF( p, 20, 0.5f ) : 0.5f,
						} );
						break;
					case 11 when p.Length >= 12: // Color Fade
						node.ColorFades.Add( new ColorFadeOp
						{
							TargetColor = RColor32( p, 0 ).WithAlpha( 1f ),
							StartTime = Math.Clamp( RF( p, 4, 0f ), 0f, 1f ),
							EndTime = Math.Clamp( RF( p, 8, 1f ), 0f, 1f ),
							EaseInOut = p.Length <= 12 || p[12] != 0,
						} );
						break;
					case 154 when p.Length >= 4: // Rotation Spin Roll
						node.SpinRollDeg += RF( p, 0 );
						break;
					case 146 when p.Length >= 4: // Rotation Spin Yaw
						node.SpinYawDeg += RF( p, 0 );
						break;
					case 33 when p.Length >= 160: // Graph Scalar
					{
						var keys = new List<ScalarKey>( 16 );
						for ( var k = 0; k < 16; k++ )
						{
							var kt = RF( p, k * 8 );
							var kv = RF( p, k * 8 + 4 );
							if ( k > 0 && kt <= keys[^1].Time && kv == 0f )
								break;
							keys.Add( new ScalarKey( kt, kv ) );
							if ( kt >= 1f ) break;
						}
						if ( keys.Count > 0 )
						{
							node.GraphScalars.Add( new GraphScalarOp
							{
								Keys = keys.ToArray(),
								Loop = p[128] != 0,
								GraphTime = RF( p, 132, 1f ),
								InLifespans = p[136] != 0,
								OutputField = RI( p, 140, 3 ),
								OutputOp = RI( p, 144, 0 ),
								OutputMin = RF( p, 152, 0f ),
								OutputMax = RF( p, 156, 1f ),
							} );
						}
						break;
					}
					case 34 when p.Length >= 308: // Graph Vector
					{
						var keys = new List<VectorKey>( 16 );
						for ( var k = 0; k < 16; k++ )
						{
							var kt = RF( p, k * 16 );
							var kv = RV( p, k * 16 + 4 );
							if ( k > 0 && kt <= keys[^1].Time && kv.LengthSquared < 1e-8f )
								break;
							keys.Add( new VectorKey( kt, kv ) );
							if ( kt >= 1f ) break;
						}
						if ( keys.Count > 0 )
						{
							node.GraphVectors.Add( new GraphVectorOp
							{
								Keys = keys.ToArray(),
								Loop = p[256] != 0,
								GraphTime = RF( p, 260, 1f ),
								InLifespans = p[264] != 0,
								OutputField = RI( p, 268, 6 ),
								OutputOp = RI( p, 272, 0 ),
								OutputMin = RV( p, 284, Vector3.Zero ),
								OutputMax = RV( p, 296, Vector3.One ),
							} );
						}
						break;
					}
					case 76 when p.Length >= 52: // Oscillate Scalar
						node.Oscillators.Add( new OscillateScalarOp
						{
							Field = RI( p, 0, 7 ),
							RateMin = RF( p, 4 ),
							RateMax = RF( p, 8 ),
							FreqMin = RF( p, 12, 1f ),
							FreqMax = RF( p, 16, 1f ),
							Proportional = p[20] != 0,
							StartMin = RF( p, 24 ),
							StartMax = RF( p, 28 ),
							EndMin = RF( p, 32, 1f ),
							EndMax = RF( p, 36, 1f ),
							Multiplier = RF( p, 44, 2f ),
							Phase = RF( p, 48, 0.5f ),
						} );
						break;
					case 39 when p.Length >= 12: // Lerp End Cap Scalar (smooth fade-out on stop!)
						node.EndCapLerps.Add( new LerpEndCapScalarOp
						{
							LerpTime = Math.Clamp( RF( p, 0, 0.25f ), 0.01f, 30f ),
							OutputField = RI( p, 4, 7 ),
							OutputValue = RF( p, 8, 0f ),
						} );
						break;
					case 116 when p.Length >= 24: // Remap Distance to Camera (1,240 uses)
					{
						var dMin = RF( p, 0, 0f );
						var dMax = RF( p, 4, 500f );
						if ( dMax > dMin + 1e-3f )
						{
							node.DistRemaps.Add( new RemapDistOp
							{
								ToCamera = true,
								DistMin = dMin,
								DistMax = dMax,
								OutputField = RI( p, 8, 16 ),
								OutputMin = RF( p, 12, 1f ),
								OutputMax = RF( p, 16, 0f ),
								ScaleInitial = p[20] != 0,
							} );
						}
						break;
					}
					case 117 when p.Length >= 24: // Remap Distance to Control Point (3,611 uses)
					{
						var dMin = RF( p, 0, 0f );
						var dMax = RF( p, 4, 500f );
						if ( dMax > dMin + 1e-3f )
						{
							node.DistRemaps.Add( new RemapDistOp
							{
								ToCamera = false,
								DistMin = dMin,
								DistMax = dMax,
								OutputField = RI( p, 8, 16 ),
								OutputMin = RF( p, 12, 1f ),
								OutputMax = RF( p, 16, 0f ),
								StartCp = Math.Clamp( RI( p, 20, 0 ), 0, 16 ),
								ScaleInitial = p.Length > 164 && p[164] != 0,
								ScaleCurrent = p.Length > 165 && p[165] != 0,
								ActiveRange = p.Length > 166 && p[166] != 0,
							} );
						}
						break;
					}
					case 126 when p.Length >= 28: // Percentage Between Control Points (159 uses)
					{
						var inMin = RF( p, 0, 0f );
						var inMax = RF( p, 4, 1f );
						if ( MathF.Abs( inMax - inMin ) > 1e-4f )
						{
							node.PctBetweenCps.Add( new PercentageBetweenCpsOp
							{
								InputMin = inMin,
								InputMax = inMax,
								OutputField = RI( p, 8, 3 ),
								OutputMin = RF( p, 12, 0f ),
								OutputMax = RF( p, 16, 1f ),
								StartCp = Math.Clamp( RI( p, 20, 0 ), 0, 16 ),
								EndCp = Math.Clamp( RI( p, 24, 1 ), 0, 16 ),
								ScaleInitial = p.Length > 28 && p[28] != 0,
								ScaleCurrent = p.Length > 29 && p[29] != 0,
								ActiveRange = p.Length > 30 && p[30] != 0,
								RadialCheck = p.Length > 31 && p[31] != 0,
							} );
						}
						break;
					}
					case 128 when p.Length >= 24: // Remap Scalar (1,187 uses — age->alpha/radius taper)
					{
						var inMin = RF( p, 4, 0f );
						var inMax = RF( p, 8, 1f );
						if ( inMax > inMin + 1e-4f )
						{
							node.ScalarRemaps.Add( new RemapScalarOp
							{
								InputField = RI( p, 0, 8 ),
								InputMin = inMin,
								InputMax = inMax,
								OutputField = RI( p, 12, 16 ),
								OutputMin = RF( p, 16, 0f ),
								OutputMax = RF( p, 20, 1f ),
								AbsInput = p.Length > 24 && p[24] != 0,
								ScaleInitial = p.Length > 25 && p[25] != 0,
							} );
						}
						break;
					}
					case 40 when p.Length >= 16: // C_OP_LerpScalar (16B — smooth radius/alpha/trailLen taper)
						node.LerpScalars.Add( new LerpScalarOp
						{
							StartTime = Math.Clamp( RF( p, 0, 0f ), 0f, 1f ),
							EndTime = Math.Clamp( RF( p, 4, 1f ), 0f, 1f ),
							OutputField = RI( p, 8, 3 ),
							OutputValue = RF( p, 12, 1f ),
						} );
						break;
					case 108 when p.Length >= 38: // C_OP_RemapCPtoScalar (40B — CP throttle/banking/intensity driver)
						node.CpScalarRemaps.Add( new RemapCpScalarOp
						{
							StartTime = RF( p, 0, -1f ),
							EndTime = RF( p, 4, -1f ),
							CpInput = Math.Clamp( RI( p, 8, 1 ), 0, 16 ),
							InputMin = RF( p, 12, 0f ),
							InputMax = RF( p, 16, 1f ),
							CpField = Math.Clamp( RI( p, 20, 0 ), 0, 2 ),
							OutputField = RI( p, 24, 7 ),
							OutputMin = RF( p, 28, 0f ),
							OutputMax = RF( p, 32, 1f ),
							ScaleInitial = p[36] != 0,
							ScaleCurrent = p[37] != 0,
						} );
						break;
					case 109 when p.Length >= 64: // C_OP_RemapCPtoVector (72B — CP color/position/velocity remaps!)
						node.CpVectorRemaps.Add( new RemapCpVectorOp
						{
							StartTime = RF( p, 0, -1f ),
							EndTime = RF( p, 4, -1f ),
							CpInput = Math.Clamp( RI( p, 8, 1 ), 0, 16 ),
							InputMin = RV( p, 12, Vector3.Zero ),
							InputMax = RV( p, 24, Vector3.One ),
							OutputField = RI( p, 36, 6 ),
							OutputMin = RV( p, 40, Vector3.Zero ),
							OutputMax = RV( p, 52, Vector3.One ),
							ScaleInitial = p.Length > 64 && p[64] != 0,
							ScaleCurrent = p.Length > 65 && p[65] != 0,
							Offset = p.Length > 66 && p[66] != 0,
							LocalSpaceCp = p.Length >= 72 ? RI( p, 68, -1 ) : -1,
						} );
						break;
					case 163 when p.Length >= 80: // C_OP_SetControlPointPositions (88B — sets blade endpoints & color CPs!)
						node.SetCpPositions.Add( new SetCpPositionsOp
						{
							Cp1 = RI( p, 0, -1 ),
							Cp1Parent = RI( p, 4, -1 ),
							Cp1Pos = RV( p, 8 ),
							Cp2 = RI( p, 20, -1 ),
							Cp2Parent = RI( p, 24, -1 ),
							Cp2Pos = RV( p, 28 ),
							Cp3 = RI( p, 40, -1 ),
							Cp3Parent = RI( p, 44, -1 ),
							Cp3Pos = RV( p, 48 ),
							Cp4 = RI( p, 60, -1 ),
							Cp4Parent = RI( p, 64, -1 ),
							Cp4Pos = RV( p, 68 ),
							UseWorldLocation = p.Length > 80 && p[80] != 0,
							HeadLocation = p.Length >= 88 ? RI( p, 84, 0 ) : 0,
						} );
						break;
					case 62 when p.Length >= 28: // Movement Maintain Position Along Path (527 uses)
						node.MaintainPath = new MaintainPathOp
						{
							MaxDistance = RF( p, 0, 0f ),
							Bulge = RF( p, 4, 0f ),
							StartCp = Math.Clamp( RI( p, 8, 0 ), 0, 16 ),
							EndCp = Math.Clamp( RI( p, 12, 1 ), 0, 16 ),
							BulgeControl = RI( p, 16, 0 ),
							MidPoint = Math.Clamp( RF( p, 20, 0.5f ), 0f, 1f ),
							NumToAssign = Math.Clamp( RF( p, 24, 8f ), 2f, 128f ),
							Loop = p.Length > 28 && p[28] != 0,
							CohesionStrength = p.Length >= 36 ? Math.Clamp( RF( p, 32, 1f ), 0f, 1f ) : 1f,
							UseParticleCount = p.Length > 36 && p[36] != 0,
						};
						break;
					case 66 when p.Length >= 16: // Movement Rotate Particle Around Axis
					{
						var axis = RV( p, 0, Vector3.Up );
						var rate = RF( p, 12, 0f );
						if ( axis.LengthSquared > 1e-5f && MathF.Abs( rate ) > 1e-4f )
						{
							node.RotateAroundAxes.Add( new RotateAroundAxisOp
							{
								Axis = axis.Normal,
								RotRateDeg = Math.Clamp( rate, -1440f, 1440f ),
								Cp = p.Length >= 20 ? Math.Clamp( RI( p, 16, 0 ), 0, 16 ) : 0,
								LocalSpace = p.Length > 20 && p[20] != 0,
							} );
						}
						break;
					}
				}
				break;

			case 2: // RENDERERS
				switch ( opType )
				{
					case 137 when p.Length >= 24: // render_animated_sprites
						if ( node.RenderKind == RenderKind.None )
							node.RenderKind = RenderKind.Sprites;
						node.AnimRate = RF( p, 0, 0f );
						node.AnimFitLifetime = p[4] != 0;
						node.SpriteOrientationType = RI( p, 8, 0 );
						node.FlipU = p[20] != 0;
						node.FlipV = p[21] != 0;
						if ( p.Length > 44 ) node.AnimUseFps = p[44] != 0;
						if ( p.Length >= 60 ) node.SpriteAlphaErosion = Math.Clamp( RF( p, 56, 0f ), 0f, 1f );
						if ( p.Length > 60 ) node.PostAlpha = p[60] != 0;
						break;
					case 143 when p.Length >= 16: // render_sprite_trail (80B)
						node.RenderKind = RenderKind.Trail;
						node.AnimRate = RF( p, 0, 0f );
						node.TrailLengthFadeInTime = MathF.Max( 0f, RF( p, 4, 0f ) );
						node.TrailMaxLength = Math.Clamp( RF( p, 8, 200f ), 0.1f, 4096f );
						node.TrailMinLength = Math.Clamp( RF( p, 12, 0f ), 0f, node.TrailMaxLength );
						node.TrailConstrainRadius = p.Length > 16 && p[16] != 0;
						if ( p.Length > 37 )
						{
							node.FlipU = p[36] != 0;
							node.FlipV = p[37] != 0;
						}
						node.TrailDecoupleVel = p.Length > 53 && p[53] != 0;
						node.TrailReverseVel = p.Length > 54 && p[54] != 0;
						break;
					case 140 when p.Length >= 24: // render_rope
					{
						node.RenderKind = RenderKind.Rope;
						node.RopeSubdivCount = Math.Clamp( RI( p, 0, 1 ), 1, 8 );
						var texScale = RF( p, 16, 0.01f );
						node.RopeTexelSize = texScale > 1e-6f ? Math.Clamp( texScale, 1e-5f, 16f ) : 0.01f;
						node.RopeScrollRate = RF( p, 20, 0f );
						if ( p.Length >= 28 ) node.RopeTexOffset = RF( p, 24, 0f );
						var flagBase = p.Length >= 64 ? 52 : 48;
						node.RopeScaleByParticleDist = p.Length > flagBase + 3 && p[flagBase + 3] != 0;
						node.RopeExtendToOrigin = p.Length > flagBase + 8 && p[flagBase + 8] != 0;
						break;
					}
					case 139: // render_ribbon (blade swipe ribbons!)
						node.RenderKind = RenderKind.Ribbon;
						if ( p.Length >= 12 )
						{
							node.RopeSubdivCount = Math.Clamp( RI( p, 0, 1 ), 1, 8 );
							node.RibbonCpStart = Math.Clamp( RI( p, 4, 0 ), 0, 16 );
							node.RibbonCpEnd = Math.Clamp( RI( p, 8, 1 ), 0, 16 );
						}
						if ( p.Length >= 32 )
						{
							node.RopeTexelSize = Math.Clamp( RF( p, 24, 4f ), 0.001f, 512f );
							node.RopeScrollRate = RF( p, 28, 0f );
						}
						if ( p.Length >= 36 ) node.RopeTexOffset = RF( p, 32, 0f );
						node.RopeExtendToOrigin = p.Length > 68 && p[68] != 0;
						break;
					case 141: // render_screen_sprite (50 uses)
						if ( node.RenderKind == RenderKind.None )
							node.RenderKind = RenderKind.Sprites;
						break;
					case 135 when p.Length >= 288: // Render models
					{
						var path = ReadAsciiZ( p, 256 ).Replace( '\\', '/' ).ToLowerInvariant();
						if ( path.EndsWith( ".rmdl", StringComparison.OrdinalIgnoreCase ) && !path.Contains( ".." ) )
						{
							if ( !path.StartsWith( "mdl/" ) )
								path = "mdl/" + path.TrimStart( '/' );
							node.RenderKind = RenderKind.Model;
							// R5 Render models local angles at +276 (yaw), +280 (pitch), +284 (roll)
							var yaw = RF( p, 276 );
							var pitch = RF( p, 280 );
							var roll = RF( p, 284 );
							node.Models.Add( new ModelRendererDef
							{
								ModelPath = path,
								LocalAngles = new Angles( pitch, yaw, roll ),
								OrientZToNormal = p[272] != 0,
								AttachToCp0 = p.Length > 808 && p[808] != 0,
								UseAnimation = p[256] != 0,
								AnimRate = RF( p, 260, 1f ),
								Skin = p.Length >= 292 ? Math.Max( 0, RI( p, 288, 0 ) ) : 0,
								SequenceName = p.Length >= 552 ? ReadAsciiZ( p[548..], 256 ) : "",
							} );
						}
						break;
					}
					case 134 when p.Length >= 12: // Render light source
						node.HasLight = true;
						node.LightIntensity = Math.Clamp( RF( p, 0, 1f ), 0.05f, 32f );
						node.LightRadiusScale = Math.Clamp( RF( p, 8, 1f ), 0.1f, 32f );
						if ( node.RenderKind == RenderKind.None )
							node.RenderKind = RenderKind.Light;
						break;
				}
				break;

			case 3: // EMITTERS
				switch ( opType )
				{
					case 27 when p.Length >= 12: // emit_continuously
						node.EmitterKind = EmitterKind.Continuous;
						node.EmitStartTime = MathF.Max( 0f, RF( p, 0 ) );
						node.EmitRate = Math.Clamp( RF( p, 4, 10f ), 0.05f, 400f );
						node.EmitDuration = MathF.Max( 0f, RF( p, 8 ) );
						if ( p.Length >= 28 )
						{
							node.EmitScaleCp = RI( p, 20, -1 );
							node.EmitScaleCpField = Math.Clamp( RI( p, 24, 0 ), 0, 2 );
						}
						break;
					case 28 when p.Length >= 12: // emit_continuously_wind (all map *_wind dust/smoke/steam!)
					{
						node.EmitterKind = EmitterKind.Continuous;
						node.EmitStartTime = MathF.Max( 0f, RF( p, 0 ) );
						var baseRate = RF( p, 4, 0f );
						var windRate = p.Length >= 40 ? MathF.Max( RF( p, 32, 0f ), RF( p, 36, 0f ) ) : 0f;
						node.EmitRate = Math.Clamp( MathF.Max( baseRate, windRate ), 0.2f, 200f );
						node.EmitDuration = MathF.Max( 0f, RF( p, 8 ) );
						break;
					}
					case 29 when p.Length >= 16: // emit_instantaneously
						// Do not let an initial-anchor burst overwrite a Continuous/Distance/Noise/MaintainCount emitter (e.g. contrails!)
						if ( node.EmitterKind == EmitterKind.None )
						{
							node.EmitterKind = EmitterKind.Instantaneous;
							node.EmitStartTime = MathF.Max( 0f, RF( p, 0 ) );
						}
						else
						{
							node.AlsoEmitInitialBurst = true;
						}
						var nMin = RI( p, 8, -1 );
						var nMax = Math.Clamp( RI( p, 12, 1 ), 1, 256 );
						node.EmitBurstMin = nMin > 0 ? Math.Min( nMin, nMax ) : nMax;
						node.EmitBurstMax = nMax;
						break;
					case 24 when p.Length >= 32: // emit noise
						node.EmitterKind = EmitterKind.Noise;
						node.EmitStartTime = MathF.Max( 0f, RF( p, 0 ) );
						node.EmitDuration = MathF.Max( 0f, RF( p, 4 ) );
						node.EmitRate = Math.Clamp( RF( p, 24, 1f ), 0f, 200f );
						node.EmitRateMax = Math.Clamp( RF( p, 28, 4f ), node.EmitRate, 200f );
						break;
					case 25 when p.Length >= 4: // emit_continuously_distance (964 uses — thruster/swipe/drop-pod trails!)
						node.EmitterKind = EmitterKind.Distance;
						node.EmitDistance = Math.Clamp( RF( p, 0, 12f ), 0.5f, 512f );
						if ( p.Length >= 8 ) node.EmitStartTime = MathF.Max( 0f, RF( p, 4 ) );
						if ( p.Length >= 20 )
						{
							node.EmitScaleCp = RI( p, 12, -1 );
							node.EmitScaleCpField = Math.Clamp( RI( p, 16, 0 ), 0, 2 );
						}
						break;
					case 26 when p.Length >= 8: // emit_maintain_count (201 uses!)
						node.EmitterKind = EmitterKind.MaintainCount;
						node.EmitStartTime = MathF.Max( 0f, RF( p, 0 ) );
						node.MaintainCount = Math.Clamp( RI( p, 4, 4 ), 1, 96 );
						break;
				}
				break;

			case 4: // FORCES
				switch ( opType )
				{
					case 183 when p.Length >= 17: // twist around axis
						node.HasTwist = true;
						node.TwistForce = RF( p, 0 );
						node.TwistAxis = RV( p, 4, Vector3.Up );
						node.TwistLocal = p[16] != 0;
						break;
					case 105 when p.Length >= 24: // random force
						node.HasRandomForce = true;
						node.RandomForceMin = RV( p, 0 );
						node.RandomForceMax = RV( p, 12 );
						break;
					case 193 when p.Length >= 8: // wind force (all *_wind map dust/smoke/steam/leaves!)
						node.HasWindForce = true;
						node.WindScale = Math.Clamp( RF( p, 0, 1f ), 0.05f, 10f );
						node.WindMaxSpeed = Math.Clamp( RF( p, 4, 80f ), 1f, 600f );
						break;
					case 182 when p.Length >= 4: // turbulent force
						node.HasTurbulence = true;
						node.TurbulenceScale = Math.Clamp( RF( p, 0, 1f ), 0.05f, 10f );
						break;
					case 98 when p.Length >= 8: // pull towards control point (847 uses!)
						node.HasPullForce = true;
						node.PullForce = Math.Clamp( RF( p, 0, 0f ), -5000f, 5000f );
						node.PullFalloff = Math.Clamp( RF( p, 4, 0f ), 0f, 4f );
						break;
					case 32 when p.Length >= 32: // cylindrical/vortex force (38 uses)
						node.HasVortexForce = true;
						node.VortexSpeed = Math.Clamp( RF( p, 16, 40f ), -2000f, 2000f );
						node.VortexVertical = Math.Clamp( RF( p, 28, 0f ), -2000f, 2000f );
						break;
				}
				break;

			case 5: // CONSTRAINTS
				switch ( opType )
				{
					case 15 when p.Length >= 8: // constrain distance (122 uses!)
						node.HasConstrainDist = true;
						node.ConstrainDistMin = MathF.Max( 0f, RF( p, 0, 0f ) );
						node.ConstrainDistMax = MathF.Max( node.ConstrainDistMin + 0.1f, RF( p, 4, 256f ) );
						break;
					case 17 when p.Length >= 24: // constrain box (47 uses!)
						node.HasConstrainBox = true;
						node.ConstrainBoxMin = RV( p, 0 );
						node.ConstrainBoxMax = RV( p, 12 );
						break;
				}
				break;
		}
	}
}
