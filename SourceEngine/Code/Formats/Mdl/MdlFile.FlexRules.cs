using System;
using System.Text;

namespace Source1;

internal sealed partial class MdlFile
{
	internal ModelFlexRules FlexRules { get; }

	readonly Dictionary<(int Descriptor, Vector4 Range), ModelFlexRules.Shape> _shapes = new();

	internal string ShapeName( int descriptor, StudioFlex flex )
	{
		var range = new Vector4( flex.Target0, flex.Target1, flex.Target2, flex.Target3 );
		if ( _shapes.TryGetValue( (descriptor, range), out var existing ) ) return existing.Name;
		var name = _flexNames[descriptor];
		if ( range != new Vector4( 0, 1, 10, 11 ) ) name += $"_pose{_shapes.Count}";
		_shapes[(descriptor, range)] = new( name, descriptor, range );
		return name;
	}

	ModelFlexRules ReadFlexRules( Stream stream )
	{
		if ( _header.NumFlexRules == 0 ) return null;
		ValidateRange<int>( stream, _header.FlexControllerOffset, checked(_header.NumFlexControllers * 5) );
		ValidateRange<int>( stream, _header.FlexRuleOffset, checked(_header.NumFlexRules * 3) );
		using var reader = new BinaryReader( stream, Encoding.UTF8, leaveOpen: true );
		var controls = new ModelFlexRules.Controller[_header.NumFlexControllers];
		for ( int i = 0; i < controls.Length; i++ )
		{
			long start = _header.FlexControllerOffset + i * 20L;
			stream.Position = start + 4;
			var name = ReadOptionalRelativeString( stream, start, reader.ReadInt32() );
			stream.Position = start + 12;
			controls[i] = new( name, reader.ReadSingle(), reader.ReadSingle() );
		}

		var rules = new ModelFlexRules.Rule[_header.NumFlexRules];
		for ( int i = 0; i < rules.Length; i++ )
		{
			long start = _header.FlexRuleOffset + i * 12L;
			stream.Position = start;
			var target = reader.ReadInt32();
			var count = reader.ReadInt32();
			var offset = start + reader.ReadInt32();
			if ( (uint)target >= _flexNames.Length ) throw new InvalidDataException( "Invalid flex rule target." );
			ValidateRange<long>( stream, offset, count );
			stream.Position = offset;
			var ops = new ModelFlexRules.Operation[count];
			for ( int j = 0; j < count; j++ )
			{
				var code = reader.ReadInt32();
				var value = reader.ReadInt32();
				if ( code == 2 && (uint)value >= controls.Length || code == 3 && (uint)value >= _flexNames.Length )
					throw new InvalidDataException( "Invalid flex rule operand." );
				ops[j] = new( code, value );
			}
			rules[i] = new( target, ops );
		}
		foreach ( var flex in _flexes )
		{
			ShapeName( flex.FlexDesc, flex );
			if ( flex.FlexPair > 0 ) ShapeName( flex.FlexPair, flex );
		}
		var lids = new List<ModelFlexRules.Lid>();
		for ( int i = 0; i < _eyeballs.Length; i++ )
		{
			var eye = _eyeballs[i];
			if ( eye.NonFacs != 0 || eye.Radius <= 0 ) continue;
			AddLid( eye.UpperLid, eye.UpperDown, eye.UpperNeutral, eye.UpperUp, eye.UpperTarget );
			AddLid( eye.LowerLid, eye.LowerDown, eye.LowerNeutral, eye.LowerUp, eye.LowerTarget );
			void AddLid( int target, int down, int neutral, int up, Vector3 heights )
			{
				if ( target == down && target == neutral && target == up ) return;
				if ( (uint)target >= _flexNames.Length || (uint)down >= _flexNames.Length ||
					(uint)neutral >= _flexNames.Length || (uint)up >= _flexNames.Length ) return;
				float Angle( float height ) => MathF.Asin( Math.Clamp( height / eye.Radius, -1f, 1f ) );
				lids.Add( new( i, target, down, neutral, up, new( Angle( heights.x ), Angle( heights.y ), Angle( heights.z ) ), eye.Radius ) );
			}
		}
		var eyes = _eyeballs.Select( e => new ModelFlexRules.Eye( GetBoneName( e.Bone ), e.Origin, e.Up.Normal,
			-e.Forward.Normal, e.ZOffset, e.IrisScale ) ).ToArray();
		return new() { Eyes = eyes, MaxEyeDeflection = MaxEyeDeflection, Eyelids = lids.Distinct().ToArray(), Controllers = controls, Descriptors = _flexNames, Rules = rules, Shapes = _shapes.Values.ToArray() };
	}
}
