using System;

namespace Descent;

// build_descent_morph.py and descent_morph_client.lua. One immutable path per mounted
// vertex, shared by all robots. The mutable vertex buffer lives only during the morph.
internal sealed partial class PolyModelLoader
{
	internal sealed record MorphBatch( Material Material, Vertex[] End, Vector3[] Start, float[] Seconds, ushort[] Indices );
	internal sealed record MorphPart( BBox Bounds, MorphBatch[] Batches, float Duration );
	static MorphBatch Paths( Material material, Vertex[] vertices, int[] indices, BBox bounds, bool root )
	{
		var start = new Vector3[vertices.Length];
		var times = new float[vertices.Length];
		var half = new Vector3( MathF.Max( -bounds.Mins.x, bounds.Maxs.x ), MathF.Max( -bounds.Mins.y, bounds.Maxs.y ),
			MathF.Max( -bounds.Mins.z, bounds.Maxs.z ) ) / 2;
		static float Ratio( float limit, float p ) => MathF.Floor( limit / 10 ) < MathF.Abs( p / 10 ) * 32768
			? limit / MathF.Abs( p ) : float.PositiveInfinity;
		for ( int i = 0; i < vertices.Length; i++ )
		{
			var p = vertices[i].Position;
			if ( root )
			{
				float k = MathF.Min( Ratio( half.x, p.x ), MathF.Min( Ratio( half.y, p.y ), Ratio( half.z, p.z ) ) );
				if ( float.IsFinite( k ) ) start[i] = p * k;
			}
			times[i] = DescentRobot.QuickMagnitude( p - start[i] ) / 30;
		}
		return new( material, vertices, start, times, Array.ConvertAll( indices, i => checked((ushort)i) ) );
	}

	internal sealed class MorphInstance
	{
		readonly ModelRenderer _renderer;
		internal readonly MorphPart Part;
		readonly float _start;
		internal MorphInstance( ModelRenderer renderer, MorphPart part, float start )
		{
			_renderer = renderer;
			Part = part;
			_start = start;
			renderer.Enabled = false;
		}
		internal void Draw( float age, Sandbox.Vertex[] buffer, RenderAttributes attributes )
		{
			float t = age - _start;
			if ( t < 0 || !_renderer.IsValid() ) return;
			var tr = _renderer.WorldTransform;
			foreach ( var b in Part.Batches )
			{
				for ( int j = 0; j < b.End.Length; j++ )
				{
					float f = b.Seconds[j] <= 0 ? 1 : Math.Clamp( t / b.Seconds[j], 0, 1 );
					ref readonly var end = ref b.End[j];
					var local = b.Start[j] + (end.Position - b.Start[j]) * f;
					buffer[j] = new Sandbox.Vertex( tr.PointToWorld( local ), tr.Rotation * end.Normal,
						tr.Rotation * end.Tangent, new Vector4( end.Uv.x, end.Uv.y, 0, 0 ) )
					{ Color = Color.White };
				}
				Graphics.Draw( buffer.AsSpan(), b.End.Length, b.Indices.AsSpan(), b.Indices.Length, b.Material, attributes );
			}
		}
		internal void Finish()
		{
			if ( _renderer.IsValid() ) _renderer.Enabled = true;
		}
	}
}
public partial class GameMount
{
	internal readonly Dictionary<(int Model, int Part), PolyModelLoader.MorphPart> MorphParts = [];
}

public sealed partial class DescentRobot
{
	PolyModelLoader.MorphInstance[] _morphs;
	SceneCustomObject _morphDraw;
	Sandbox.Vertex[] _drawBuffer;
	void DrawMorph( SceneObject obj )
	{
		if ( _morphs is null || !Active ) return;
		float age = MathF.Max( 0, Time.Now - MorphStart );
		foreach ( var part in _morphs ) part.Draw( age, _drawBuffer, _morphDraw.Attributes );
	}
	void StartGeometry()
	{
		if ( Application.IsHeadless ) return;
		var model = PolyModel;
		var paths = GameMount.Current.MorphParts;
		// Snapshot children and their mounted meshes can arrive in different ticks.
		// Never publish a partial morph or hide a renderer before all paths exist.
		if ( _parts.Length != model.SubmodelCount ) BindParts( model.SubmodelCount );
		int capacity = 0;
		for ( int i = 0; i < _parts.Length; i++ )
		{
			if ( !_parts[i].IsValid() ) { BindParts( model.SubmodelCount ); return; }
			if ( !paths.TryGetValue( (Info.ModelNumber, i), out var path ) ) return;
			foreach ( var batch in path.Batches ) capacity = Math.Max( capacity, batch.End.Length );
		}
		if ( capacity == 0 ) return;
		_morphs = new PolyModelLoader.MorphInstance[_parts.Length];
		for ( int i = 0; i < _parts.Length; i++ )
		{
			var part = paths[(Info.ModelNumber, i)];
			float delay = 0;
			for ( int j = i; j > 0; )
			{
				j = model.SubmodelParents[j];
				delay += paths[(Info.ModelNumber, j)].Duration;
			}
			_morphs[i] = new( _parts[i], part, delay );
		}
		_drawBuffer = new Sandbox.Vertex[capacity];
		_morphDraw = new SceneCustomObject( Scene.SceneWorld ) { RenderOverride = DrawMorph };
		_morphDraw.Flags.IsOpaque = true;
		_morphDraw.Flags.CastShadows = false;
		_morphDraw.Bounds = BBox.FromPositionAndSize( WorldPosition, VisualRadius * 2 );
	}
	void EndGeometry()
	{
		if ( _morphs is null ) return;
		foreach ( var morph in _morphs ) morph.Finish();
		_morphs = null;
		_morphDraw?.Delete();
		_morphDraw = null;
		_drawBuffer = null;
	}

	protected override void OnDisabled()
	{
		ResetModelLight();
		ReleaseRelationships();
		StopAmbient();
		base.OnDisabled();
	}

	protected override void OnDestroy()
	{
		EndGeometry();
		StopAmbient();
		base.OnDestroy();
	}
}
