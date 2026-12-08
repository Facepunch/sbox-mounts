namespace UnrealEngine2.Formats;

internal sealed record UnrealParticleEmitter
{
	public string Texture, Mesh;
	public int Columns = 1, Rows = 1, Count = 1;
	public Vector2 Size, Life;
	public BBox StartRotation, RotationRate;
	public Vector3 ReverseSpinChance;
	public bool SpinParticles, UseCollision;
	public Vector2 Spin => new( StartRotation.Mins.x, StartRotation.Maxs.x );
	public Vector2 SpinRate => new( RotationRate.Mins.x, RotationRate.Maxs.x );
	bool useSizeScale;
	Vector2[] sizeScale;
	public float SizeScaleRepeats, ColorScaleRepeats;
	public Vector2[] SizeScale => useSizeScale ? sizeScale : null;
	public float Rate, FadeInEnd, FadeOutStart;
	public byte DirectionMode;
	public Vector3 ProjectionNormal;
	public bool FadeIn, FadeOut, UseColorScale;
	public bool RandomSubdivision, BlendSubdivisions;
	public Vector2 Delay;
	BBox locationRange;
	Vector3 locationOffset;
	public BBox Location => new( locationRange.Mins + locationOffset, locationRange.Maxs + locationOffset );
	public BBox Velocity, VelocityLoss;
	public byte LocationShape, VelocityDirection;
	public Vector2 SphereRadius, RadialSpeed;
	public byte BeamEndMode;
	public Vector2 BeamDistance;
	public int LowPoints, HighPoints;
	public BBox LowNoise, HighNoise;
	public float BeamTextureU;
	public Vector3 Acceleration;
	public byte DrawStyle = 3, CoordinateSystem, RotationSource;
	public record struct ColorKey( float Time, uint Bgra );
	public ColorKey[] Colors;

	public static UnrealParticleEmitter Read( ExportReader reader, UnrealPackage package, string owner, UnrealParticleEmitter defaults = null )
	{
		var emitter = defaults is null ? new UnrealParticleEmitter() : defaults with { };
		while ( reader.ReadTag( out var tag ) )
		{
			switch ( tag.Name )
			{
				case "UseCollision": emitter.UseCollision = tag.BoolValue; break;
				case "UseDirectionAs": emitter.DirectionMode = reader.ReadByte(); break;
				case "ProjectionNormal":
					var normal = reader.ReadVector();
					emitter.ProjectionNormal = normal.WithY( -normal.y );
					break;
				case "FadeIn": emitter.FadeIn = tag.BoolValue; break;
				case "FadeInEndTime": emitter.FadeInEnd = reader.ReadSingle(); break;
				case "FadeOut": emitter.FadeOut = tag.BoolValue; break;
				case "FadeOutStartTime": emitter.FadeOutStart = reader.ReadSingle(); break;
				case "DrawStyle": emitter.DrawStyle = reader.ReadByte(); break;
				case "UseRotationFrom": emitter.RotationSource = reader.ReadByte(); break;
				case "DetermineEndPointBy": emitter.BeamEndMode = reader.ReadByte(); break;
				case "BeamDistanceRange": emitter.BeamDistance = reader.ReadRange( tag ); break;
				case "LowFrequencyPoints": emitter.LowPoints = reader.ReadInt32(); break;
				case "HighFrequencyPoints": emitter.HighPoints = reader.ReadInt32(); break;
				case "LowFrequencyNoiseRange": emitter.LowNoise = VectorRange( tag ); break;
				case "HighFrequencyNoiseRange": emitter.HighNoise = VectorRange( tag ); break;
				case "BeamTextureUScale": emitter.BeamTextureU = reader.ReadSingle(); break;
				case "CoordinateSystem": emitter.CoordinateSystem = reader.ReadByte(); break;
				case "InitialDelayRange": emitter.Delay = reader.ReadRange( tag ); break;
				case "VelocityLossRange": emitter.VelocityLoss = VectorRange( tag, false ); break;
				case "StartVelocityRange": emitter.Velocity = VectorRange( tag ); break;
				case "Acceleration":
					var acceleration = reader.ReadVector();
					emitter.Acceleration = acceleration.WithY( -acceleration.y );
					break;
				case "StartLocationShape": emitter.LocationShape = reader.ReadByte(); break;
				case "SphereRadiusRange": emitter.SphereRadius = reader.ReadRange( tag ); break;
				case "GetVelocityDirectionFrom": emitter.VelocityDirection = reader.ReadByte(); break;
				case "StartVelocityRadialRange": emitter.RadialSpeed = reader.ReadRange( tag ); break;
				case "StartLocationRange": emitter.locationRange = VectorRange( tag ); break;
				case "StartLocationOffset":
					var offset = reader.ReadVector();
					emitter.locationOffset = offset.WithY( -offset.y );
					break;
				case "UseColorScale": emitter.UseColorScale = tag.BoolValue; break;
				case "ColorScaleRepeats": emitter.ColorScaleRepeats = reader.ReadSingle(); break;
				case "ColorScale": emitter.Colors = reader.ReadArray( tag, ColorScaleKey ); break;
				case "Texture": emitter.Texture = package.ObjectPath( reader.ReadIndex(), owner ); break;
				case "StaticMesh":
					int mesh = reader.ReadIndex();
					emitter.Mesh = mesh == 0 ? null : package.ObjectPath( mesh, owner );
					break;
				case "TextureUSubdivisions": emitter.Columns = reader.ReadInt32(); break;
				case "TextureVSubdivisions": emitter.Rows = reader.ReadInt32(); break;
				case "UseRandomSubdivision": emitter.RandomSubdivision = tag.BoolValue; break;
				case "BlendBetweenSubdivisions": emitter.BlendSubdivisions = tag.BoolValue; break;
				case "MaxParticles": emitter.Count = reader.ReadInt32(); break;
				case "InitialParticlesPerSecond": emitter.Rate = reader.ReadSingle(); break;
				case "LifetimeRange": emitter.Life = reader.ReadRange( tag ); break;
				case "StartSizeRange": emitter.Size = XRange( tag ); break;
				case "StartSpinRange": emitter.StartRotation = VectorRange( tag, false ); break;
				case "SpinParticles": emitter.SpinParticles = tag.BoolValue; break;
				case "SpinCCWorCW": emitter.ReverseSpinChance = reader.ReadVector(); break;
				case "SpinsPerSecondRange": emitter.RotationRate = VectorRange( tag, false ); break;
				case "UseSizeScale": emitter.useSizeScale = tag.BoolValue; break;
				case "SizeScaleRepeats": emitter.SizeScaleRepeats = reader.ReadSingle(); break;
				case "SizeScale": emitter.sizeScale = reader.ReadArray( tag, ScaleKey ); break;
			}
			reader.BaseStream.Position = tag.End;
		}
		return emitter;

		ColorKey ColorScaleKey()
		{
			float time = 0;
			uint color = 0;
			while ( reader.ReadTag( out var field ) )
			{
				if ( field.Name == "RelativeTime" ) time = reader.ReadSingle();
				if ( field.Name == "Color" ) color = reader.ReadUInt32();
				reader.BaseStream.Position = field.End;
			}
			return new( time, color );
		}

		BBox VectorRange( PropertyTag parent, bool mirrorY = true )
		{
			Vector2 x = default, y = default, z = default;
			while ( reader.ReadTag( parent, out var field ) )
			{
				switch ( field.Name )
				{
					case "X": x = reader.ReadRange( field ); break;
					case "Y": y = reader.ReadRange( field ); break;
					case "Z": z = reader.ReadRange( field ); break;
				}
				reader.BaseStream.Position = field.End;
			}
			return new BBox( new Vector3( x.x, mirrorY ? -y.y : y.x, z.x ), new Vector3( x.y, mirrorY ? -y.x : y.y, z.y ) );
		}

		Vector2 XRange( PropertyTag parent )
		{
			var range = Vector2.Zero;
			while ( reader.ReadTag( parent, out var field ) )
			{
				if ( field.Name == "X" ) range = reader.ReadRange( field );
				reader.BaseStream.Position = field.End;
			}
			return range;
		}
		Vector2 ScaleKey()
		{
			var key = Vector2.Zero;
			while ( reader.ReadTag( out var field ) )
			{
				if ( field.Name == "RelativeTime" ) key.x = reader.ReadSingle();
				if ( field.Name == "RelativeSize" ) key.y = reader.ReadSingle();
				reader.BaseStream.Position = field.End;
			}
			return key;
		}
	}
}
