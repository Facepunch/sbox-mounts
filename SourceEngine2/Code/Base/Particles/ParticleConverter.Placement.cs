using Sandbox;
using System.Collections.Generic;
using KV = System.Collections.Generic.Dictionary<string, object>;

namespace SourceEngine2.Base;

sealed partial class ParticleConverter
{
	Dictionary<int, GameObject> points;

	// Keep the emitter below its own ParticleEffect. Only create anchors that are actually referenced.
	GameObject Point( int index )
	{
		if ( index <= 0 ) return Root;
		points ??= [];
		if ( points.TryGetValue( index, out var point ) ) return point;

		var offset = PointOffset( index );
		point = new GameObject( Root, true, offset.HasValue ? $"Offset {index}" : $"cpoint{index}" );
		point.LocalPosition = offset ?? Vector3.Zero;
		points.Add( index, point );
		return point;
	}

	Vector3? PointOffset( int index )
	{
		Vector3? result = null;
		foreach ( var op in data.Entries( "m_PreEmissionOperators" ) )
		{
			var count = op.Text( "_class" ) switch
			{
				"C_OP_SetSingleControlPointPosition" => 1,
				"C_OP_SetControlPointPositions" => 4,
				_ => 0
			};
			if ( op.Flag( "m_bUseWorldLocation" ) ) continue;
			for ( int i = 1; i <= count; i++ )
			{
				if ( op.Index( $"m_nCP{i}", i ) != index ) continue;
				var key = $"m_vecCP{i}Pos";
				if ( op.ContainsKey( key ) && op.Input( key ).Text( "m_nType" ) is null or "PVEC_TYPE_LITERAL" )
					result = op.Vector( key );
			}
		}
		return result ?? parent?.PointOffset( index );
	}

	void AddPath( KV op )
	{
		var path = op.Input( "m_PathParams" );
		var line = Root.AddComponent<ParticlePath>();
		line.Start = Point( path.Index( "m_nStartControlPointNumber" ) );
		line.End = Point( path.Index( "m_nEndControlPointNumber" ) );
		line.StartOffset = path.Vector( "m_vStartPointOffset" );
		line.EndOffset = path.Vector( "m_vEndOffset" );
		line.Radius = op.Number( "m_fMaxDistance" );
		if ( op.Text( "_class" ) == "C_INIT_CreateSequentialPathV2" )
		{
			line.Steps = op.Index( "m_flNumToAssign", Effect.MaxParticles );
			line.Loop = op.Flag( "m_bLoop", true );
		}
	}

	void Inherit( KV op )
	{
		var spawn = op.Text( "_class" ) == "C_INIT_CreateFromParentParticles";
		var field = spawn ? 0 : op.Index( "m_nFieldOutput", 3 );
		if ( field is not (0 or 2 or 3 or 6 or 21) ) return;
		var source = Root.GetOrAddComponent<ParticleInheritance>();
		source.Source = parent.Effect;
		source.Randomize = op.Flag( "m_bRandomDistribution" );
		source.Stride = op.Index( "m_nIncrement", 1 );
		if ( spawn ) source.VelocityScale = op.Number( "m_flVelocityScale" );
		switch ( field )
		{
			case 0: source.Position = true; break;
			case 2: source.VelocityScale = op.Number( "m_flScale", 1 ); break;
			case 3: source.Size = op.Number( "m_flScale", 1 ); break;
			case 6:
				source.Tint = op.Number( "m_flScale", 1 );
				Effect.ApplyColor = false;
				break;
			case 21: source.Orientation = true; break;
		}
	}
}
