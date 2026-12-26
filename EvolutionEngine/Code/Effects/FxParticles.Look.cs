using System;
using EvolutionEngine.Formats;

namespace EvolutionEngine;

public sealed partial class FxParticles
{
	/// <summary>The most particles that one system has at a time. The game has thousands, on the graphics card.</summary>
	const int MostParticles = 300;

	enum Shape
	{
		Billboard,
		/// <summary>Is as long as it goes in a moment, in the direction it goes in.</summary>
		Line,
		/// <summary>A line that flies like a bullet.</summary>
		Tracer,
		/// <summary>Is flat on what it comes from.</summary>
		Plane,
		/// <summary>Tumbles.</summary>
		Spinning,
		Model,
		Ribbon
	}

	enum Nozzle
	{
		Box,
		Sphere,
		Shell,
		Disc,
		/// <summary>Along the bones of the character that the effect is on.</summary>
		Body
	}

	/// <summary>Everything about a system that is the same each time it plays, in the units of the game.</summary>
	sealed class Look
	{
		static FxLibrary _library;
		static readonly Dictionary<string, Look> _looks = [];

		public Shape Shape;
		public Sprite Sprite;
		/// <summary>How much of the engine's light falls on smoke, judged by eye.</summary>
		const float SmokeLight = 0.45f;
		/// <summary>How bright the brightest channel of blood is.</summary>
		const float BloodLight = 0.045f;
		public Texture Distortion;
		public Model[] Models;
		public Material ModelMaterial, TrailMaterial;
		public Texture TrailTexture;
		public bool Additive, IsLit, IsLocal, Collides;
		public float Feather, CameraFade, Bounce;
		/// <summary>The engine makes sprites as wide as their texture, and this undoes it.</summary>
		public float WidthFactor = 1;
		public int Frames = 1;

		/// <summary>The size is how wide a sprite is, in metres. A muzzle's smoke of 0.5 and a hit's of 0.8 fit that, and would be too large as half of the width.</summary>
		public (float Min, float Max) Life, Size, Aspect, Spin, Mass, Speed, Deviation, Inherit;
		public float Growth, Drag, Stretch;
		/// <summary>Values at even steps, which are quicker to look up for each particle than the points of a curve.</summary>
		public float[] SizeByLife, SpinByLife, FadeByLife, RateByTime;
		public float FadeIn, FadeOut = 1;
		/// <summary>The colours over the life. With only two and <see cref="IsColorRandom"/>, each particle has one in between.</summary>
		public Color[] Colors;
		public bool IsColorRandom, IsRolled, IsFullyRotated;
		public bool IsAnimated, IsFrameRandom;
		public float AnimationLoops = 1;
		public (float Min, float Max) AnimationPower = (1, 1);

		public Nozzle Nozzle;
		/// <summary>The size of the box, or the diameters, in the engine's directions.</summary>
		public Vector3 NozzleSize;
		public bool IsOutward;
		public Vector3 Push;
		public (float Min, float Max) PushScale = (1, 1);
		public Vector3 Flow, FlowEnd, FlowScale = Vector3.One;
		/// <summary>Whether the flow pushes, instead of carrying along.</summary>
		public bool IsFlowForce;

		public (float Min, float Max) Delay, EmissionTime, First, Rate;
		public float Probability = 1, PerMeter, LifeSpan;
		public int Kept;
		public float RibbonSegment, RibbonRepeat, RibbonScroll;

		/// <summary>How many there would be at a time in the game.</summary>
		public float Alive;
		public bool IsContinuous => Rate.Max > 0 || PerMeter > 0 || Kept > 0;

		/// <summary>Returns null when there is nothing to draw.</summary>
		public static Look Find( FxContext context, FxData data )
		{
			// Another library means that the game was mounted again, which makes the old textures invalid.
			if ( _library != context.Library )
			{
				_library = context.Library;
				_looks.Clear();
				_flipbooks.Clear();
			}
			if ( _looks.TryGetValue( data.Path, out var look ) ) return look;
			look = new Look();
			bool isGpu = data.Kind == FxKind.GpuParticles;
			if ( isGpu ) look.ReadGpu( data );
			else look.ReadCpu( data );
			look.ReadShared( data );
			if ( data.Is( "DrawRelativeToCamera" ) || !look.LoadDrawing( context.Mount, data, isGpu ) ) return _looks[data.Path] = null;
			// The engine takes the colours of models and lines as they look on screen.
			if ( look.Shape is Shape.Model or Shape.Ribbon ) look.Colors = look.Colors.Select( x => new Color( MathF.Pow( x.r, 1 / 2.2f ), MathF.Pow( x.g, 1 / 2.2f ), MathF.Pow( x.b, 1 / 2.2f ), x.a ) ).ToArray();
			return _looks[data.Path] = look;
		}

		void ReadCpu( FxData data )
		{
			Shape = data.Text( "Shape" ) switch
			{
				"SH_LINE" => Shape.Line,
				"SH_TRACER" => Shape.Tracer,
				"SH_PLANE" => Shape.Plane,
				"SH_SPIN_SPRITE" => Shape.Spinning,
				"SH_MESH" => Shape.Model,
				"SH_RIBBON" => Shape.Ribbon,
				_ => Shape.Billboard
			};
			Life = data.Range( "Life", 1, 1 );
			Size = data.Range( "Size", 1, 1 );
			Aspect = data.Range( "Aspect", 1, 1 );
			Growth = data.Number( "GrowthRate" );
			SizeByLife = Steps( data.Curve( "SizeByLife" ) );
			Spin = data.Range( "Spin" );
			SpinByLife = Steps( data.Curve( "SpinByLife" ) );
			IsRolled = data.Is( "RandOrientation" );
			IsFullyRotated = data.Is( "MeshFullRotation" );
			Stretch = data.Number( "VelocityStretch", 1 );

			ReadColors( data );
			if ( data.Numbers( "FadeInOut" ) is { Length: 2 } fade ) (FadeIn, FadeOut) = (fade[0], fade[1]);
			FadeByLife = Steps( data.Curve( "FadeByLife" ) );
			IsAnimated = data.Is( "AnimateTiles" );
			IsFrameRandom = data.Is( "RandomStartFrame" );
			AnimationLoops = data.Number( "AnimateRate", 1 );
			AnimationPower = data.Range( "AnimatePower", 1, 1 );

			Speed = data.Range( "Speed" );
			float deviation = data.Number( "NozzleDev" );
			Deviation = (deviation, deviation);
			Drag = data.Number( "Drag" );
			Mass = data.Range( "Mass" );
			Inherit = data.Range( "InheritVelocity" );
			Push = FxSpace.Direction( data.Numbers( "PushVector" ) );
			PushScale = data.Range( "PushMass", 1, 1 );
			Flow = Extents( data.Numbers( "FlowVelocity" ) );
			FlowEnd = data["FlowVelocityEndLife"] is null ? Flow : Extents( data.Numbers( "FlowVelocityEndLife" ) );
			Collides = data.Is( "Collide" ) || data.Is( "LightweightCollision" );
			Bounce = data.Number( "Resilience", 0.3f );

			Nozzle = data.Text( "Nozzle" ) switch
			{
				"SPHERE" or "MESH" => Nozzle.Sphere,
				"PARENT_SKELETON" or "PARENT_MESH" => Nozzle.Body,
				"SHELL" => Nozzle.Shell,
				"DISC" => Nozzle.Disc,
				_ => Nozzle.Box
			};
			IsOutward = Nozzle != Nozzle.Box;
			NozzleSize = IsOutward ? new Vector3( data.Number( "NozzleSize", 0.2f ) * 2 ) : Extents( data.Numbers( "NozzleBox" ) );

			Delay = data.Range( "SpawnDelay" );
			EmissionTime = data.Range( "EmissionTime", float.PositiveInfinity, float.PositiveInfinity );
			// A burst is what one shot of a gun makes, and it is not on top of what a system starts with.
			bool hasFirst = data["InitialCount"] is not null;
			First = data.Range( hasFirst ? "InitialCount" : "BurstCount" );
			Probability = hasFirst ? 1 : data.Number( "BurstProbability", 1 );
			Rate = data.Range( "SpewCount" );
			PerMeter = data.Range( "VelocityCount" ).Max;
			Kept = (int)data.Range( "RegenCount" ).Max;
			LifeSpan = data.Number( "LifeSpan" );

			RibbonSegment = data.Number( "RibbonSegmentLength", 0.1f );
			RibbonRepeat = data.Is( "RibbonTextureStretch" ) ? 0 : data.Number( "RibbonTextureScale", 1 );
			RibbonScroll = data.Number( "RibbonTextureScrollRate" );
		}

		void ReadGpu( FxData data )
		{
			Shape = Shape.Line;
			Life = data.Range( "life", 1, 1 );
			Size = data.Range( "size", 0.01f, 0.01f );
			Aspect = (1, 1);
			SizeByLife = Steps( data.Curve( "sizeByLifeMultiplier" ) );
			Stretch = data.Number( "streaksFactor", 1 );
			if ( Stretch == 0 )
			{
				Shape = Shape.Billboard;
				IsRolled = true;
			}

			int colors = Math.Clamp( (int)data.Number( "numColors", 1 ), 1, 4 );
			Colors = Enumerable.Range( 0, colors ).Select( x => data.Numbers( $"colorKeys[{x}]" ) is { Length: >= 3 } c ? new Color( c[0], c[1], c[2], c.Length > 3 ? c[3] : 1 ) : Color.White ).ToArray();
			// All materials of these fade like this unless they say otherwise.
			(FadeIn, FadeOut) = (0.05f, 0.75f);
			IsFrameRandom = true;

			Speed = data.Range( "velocity" );
			Deviation = data.Range( "velocityDeviation" );
			Drag = data.Number( "drag" );
			Mass = data.Range( "mass" );
			Inherit = data.Range( "inheritVelocity" );
			IsFlowForce = true;
			Flow = Extents( data.Numbers( "flowForce" ) );
			FlowEnd = data["flowForceEnd"] is null ? Flow : Extents( data.Numbers( "flowForceEnd" ) );
			if ( data.Numbers( "flowScale" ) is { Length: 3 } scale ) FlowScale = Extents( scale );
			Bounce = data.Number( "resilience", 0.3f );

			Nozzle = data.Text( "spawnShape" ) switch
			{
				"SP_CONE" or "SP_BOX" => Nozzle.Box,
				"SP_DISC" => Nozzle.Disc,
				_ => Nozzle.Sphere
			};
			IsOutward = Nozzle != Nozzle.Box;
			NozzleSize = Extents( data.Numbers( "spawnScale" ) );

			Delay = data.Range( "spawnDelay" );
			float count = data.Number( "SpawnRate", 1000 ), time = data.Range( "EmissionTime" ).Max;
			// The rate is per second, or the whole amount for a system that fires once.
			bool isOnce = data.Is( "fireOnce", true );
			if ( isOnce && time <= 0 ) First = (count, count);
			else Rate = isOnce ? (count / time, count / time) : (count, count);
			EmissionTime = time > 0 ? (time, time) : (float.PositiveInfinity, float.PositiveInfinity);

			// Each one that collides looks for walls every frame, so only the few large ones do.
			Collides = data.Is( "useCollisions", true ) && Mass.Max > 0 && (isOnce ? count : count * Life.Max) <= 60;
		}

		void ReadShared( FxData data )
		{
			IsLocal = data.Is( "DrawRelative" ) || data.Is( "localSimulation" );
			RateByTime = Steps( data.Curve( "SpawnCurve" ) );
			// A life of nothing would end before it is seen.
			Life = (MathF.Max( Life.Min, 0.01f ), MathF.Max( Life.Max, 0.01f ));
			Alive = MathF.Max( First.Max + Rate.Max * Life.Max, Kept );
		}

		static float[] Steps( FxCurve curve ) => curve is null ? null : Enumerable.Range( 0, 65 ).Select( x => curve.At( x / 64f ) ).ToArray();

		void ReadColors( FxData data )
		{
			var keys = data.List( "ColorKeys" ).Items.Select( x => FxData.ColorOf( FxData.NumbersOf( x ) ) ).OfType<Color>().Select( Linear ).ToArray();
			if ( keys.Length > 0 )
			{
				Colors = keys;
				return;
			}
			IsColorRandom = true;
			Colors = [Linear( FxData.ColorOf( data.Numbers( "ColorMin" ) ) ?? Color.White ), Linear( FxData.ColorOf( data.Numbers( "ColorMax" ) ) ?? Color.White )];
		}

		/// <summary>Sprites take their colours as amounts of light.</summary>
		static Color Linear( Color color ) => new( MathF.Pow( color.r, 2.2f ), MathF.Pow( color.g, 2.2f ), MathF.Pow( color.b, 2.2f ), color.a );

		/// <summary>Sizes along the axes of the game, along those of the engine.</summary>
		static Vector3 Extents( float[] v )
		{
			var direction = FxSpace.Direction( v );
			return new( MathF.Abs( direction.x ), MathF.Abs( direction.y ), MathF.Abs( direction.z ) );
		}

		bool LoadDrawing( WarframeMount mount, FxData data, bool isGpu )
		{
			var path = data.Link( isGpu ? "drawingMaterial" : "Material" );
			var changes = data.MaterialParams();
			if ( Shape == Shape.Model ) return LoadModels( mount, data, path, changes );
			if ( path is null || FxMaterials.Sprite( mount, path, changes ) is not { } sprite || !sprite.Texture.IsValid() ) return false;

			Additive = sprite.Additive;
			bool isBlood = !sprite.HasOwnColor && Colors.All( IsBlood );
			for ( int i = 0; i < Colors.Length; i++ ) Colors[i] = Tinted( sprite.HasOwnColor ? Color.White.WithAlpha( Colors[i].a ) : Colors[i], sprite.Tint );
			if ( Shape == Shape.Ribbon )
			{
				TrailMaterial = FxMaterials.Create( mount, path, changes );
				TrailTexture = sprite.Texture;
				// The material has the tint already.
				if ( TrailMaterial.IsValid() ) ReadColors( data );
				return true;
			}

			var texture = sprite.Texture;
			Frames = Math.Clamp( sprite.Columns * sprite.Rows, 1, MostFrames );
			if ( Frames > 1 )
			{
				texture = Flipbook( texture, sprite.Columns, sprite.Rows );
				if ( texture is null ) return false;
			}
			else
			{
				WidthFactor = texture.Height / (float)Math.Max( texture.Width, 1 );
			}

			// Some only bend what is behind them, and their texture is a map of directions instead of a picture.
			if ( data.Is( "DistortionEffect" ) && !data.Is( "VisibleDistortion" ) )
			{
				if ( !path.Contains( "Distort", StringComparison.Ordinal ) && !path.Contains( "HeatHaze", StringComparison.Ordinal ) ) return false;
				Distortion = FxMaterials.Directions( mount, path );
				if ( Distortion is null || Frames > 1 ) return false;
				Additive = false;
				WidthFactor = 1;
			}
			Sprite = Sprite.FromTexture( Distortion is null ? texture : Texture.Transparent );
			if ( data.Numbers( "Pivot" ) is { Length: 3 } pivot && pivot[1] != 0 )
				Sprite.Animations[0].Origin = Shape is Shape.Line or Shape.Tracer ? new Vector2( 0.5f + pivot[1] / 4, 0.5f ) : new Vector2( 0.5f, 0.5f + pivot[1] / 4 );

			IsLit = data.Is( "UseLightProbes" ) && !Additive;
			if ( IsLit )
			{
				// Smoke gets the full sun from the engine on all sides, which makes it white.
				float light = SmokeLight * (changes.GetValueOrDefault( "LightingAtten" ) is { Length: > 0 } amount ? amount[0] : 1);
				Colors = Colors.Select( x => Tinted( x, new Color( light, light, light ) ) ).ToArray();
			}
			if ( isBlood ) Colors = Colors.Select( x => new Color( BloodLight, x.g / MathF.Max( x.r, 0.0001f ) * BloodLight, x.b / MathF.Max( x.r, 0.0001f ) * BloodLight, x.a ) ).ToArray();
			CameraFade = data.Is( "InvertEyeFadeDist" ) ? 0 : data.Number( "EyeFadeDist" ) * InchesPerMeter;
			// Large soft ones would show a hard line where they go through the ground.
			if ( Shape == Shape.Billboard && Size.Max > 0.3f ) Feather = MathF.Min( Size.Max * InchesPerMeter * 0.25f, 24 );
			return true;
		}

		/// <summary>A red that is nearly black, which only the lighting of the game brings out.</summary>
		static bool IsBlood( Color color ) => color.r is > 0.005f and < 0.1f && color.r > color.g * 5 && color.r > color.b * 5;

		static Color Tinted( Color color, Color tint ) => new( color.r * tint.r, color.g * tint.g, color.b * tint.b, color.a * tint.a );

		bool LoadModels( WarframeMount mount, FxData data, string material, Dictionary<string, float[]> changes )
		{
			var (folder, items) = data.List( "ParticleMeshes" );
			var paths = items.Where( x => PropertyNode.IsSet( x.Value ) ).Select( x => PackagesBin.ResolvePath( folder, x.Value ) ).Where( mount.ModelHeaders.Contains ).ToArray();
			Models = paths.Select( x => Model.Load( $"mount://{mount.Ident}{x}.vmdl" ) ).Where( x => x.IsValid() && !x.IsError ).ToArray();
			if ( Models.Length == 0 ) return false;

			// Flashes have a material that glows. Shells are lit, and keep the one of their model.
			if ( material is null )
			{
				var header = new AssetReader( mount.ModelHeaders.Read( paths[0] ) );
				if ( ModelData.ReadMaterials( AssetHeader.Read( ref header ).Attributes ).FirstOrDefault() is not { Length: > 0 } name ) return true;
				material = PackagesBin.ResolvePath( PackagesBin.FolderOf( paths[0] ), name );
				if ( !IsBlended( mount, material ) ) return true;
			}
			ModelMaterial = FxMaterials.Create( mount, material, changes );
			return true;
		}

		static bool IsBlended( WarframeMount mount, string material )
		{
			if ( !mount.PackagesBin.Contains( material ) ) return false;
			var entry = mount.ModelHeaders.Read( material );
			var own = "";
			if ( entry.Length > 0 )
			{
				var reader = new AssetReader( entry );
				own = AssetHeader.Read( ref reader ).Attributes;
			}
			return new MaterialData( mount.PackagesBin, material, own )["Blend"] is "BLEND_ADD" or "BLEND_ALPHA" or "BLEND_PREMULT_ALPHA";
		}
	}
}
