using System;
using System.Collections.Generic;
using System.Threading;
using HarmonyLib;
using VRage.Collections;
using VRage.Render.Scene;
using VRage.Utils;
using VRageRender;

namespace CharacterCreator
{
	/// <summary>
	/// Frees the shapes the sliders only passed through: the mesh in the renderer (which otherwise keeps every mesh
	/// until the game closes), the model's data and its file. A shape goes once it has been off the player's character
	/// for a second, no lasting character uses it, and nothing in the renderer draws it any more. Main thread only,
	/// but for Renderer.Free.
	/// </summary>
	public static class Leftovers
	{
		const int Wait = 60;        // updates a shape has to be out of use, and between two questions to the renderer
		const int MaxMisses = 10;   // questions after which a mesh the renderer never loaded isn't waited for any more

		static readonly List<Shape> s_shapes = new List<Shape>();
		static Question s_question;
		static int s_pause;
		static bool s_rendererOff;

		enum State
		{
			InUse,
			NotLoaded,
			Freed,
		}

		/// <summary>This model is about to be made for the player's character; it may turn out to be a passing one.</summary>
		public static void Note(string path)
		{
			Shape shape = s_shapes.Find(s => s.Path == path);
			if (shape == null)
				s_shapes.Add(shape = new Shape { Path = path });
			shape.Idle = 0;
			shape.Misses = 0;
		}

		/// <summary>Each frame, in a world or not. The three are the models the character needs now, any may be null.</summary>
		public static void Update(string worn, string wanted, string making)
		{
			if (s_shapes.Count == 0)
				return;
			foreach (Shape s in s_shapes)
			{
				if (Same(s.Path, worn) || Same(s.Path, wanted) || Same(s.Path, making))
				{
					s.Idle = 0;
					s.Misses = 0;
				}
				else
				{
					s.Idle++;
				}
			}
			if (s_question != null)
			{
				if (!s_question.Answered)
					return;
				Question answer = s_question;
				s_question = null;
				Take(answer);
			}
			if (++s_pause < Wait)
				return;
			s_pause = 0;
			s_shapes.RemoveAll(s => Bodies.Lasting(s.Path));
			Shape[] idle = s_shapes.FindAll(s => s.Idle >= Wait).ToArray();
			if (idle.Length > 0)
				Ask(idle);
		}

		static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

		static void Ask(Shape[] shapes)
		{
			var question = new Question { Shapes = shapes, States = new State[shapes.Length] };
			if (!s_rendererOff)
			{
				try
				{
					Renderer.Enqueue(() => Answer(question));
					s_question = question;
					return;
				}
				catch (Exception e)
				{
					RendererFailed(e);
				}
			}

			// The meshes stay, as the game leaves them; the model's own data can still go.
			foreach (Shape s in shapes)
			{
				Bodies.Discard(s.Path, deleteFile: false);
				s_shapes.Remove(s);
			}
		}

		/// <summary>On the render thread, between two frames.</summary>
		static void Answer(Question question)
		{
			try
			{
				Renderer.Free(question.Shapes, question.States);
			}
			catch (Exception e)
			{
				question.Error = e;
			}
			question.Answered = true;
		}

		static void Take(Question answer)
		{
			if (answer.Error != null)
				RendererFailed(answer.Error);
			int freed = 0;
			for (int i = 0; i < answer.Shapes.Length; i++)
			{
				Shape s = answer.Shapes[i];
				State state = answer.States[i];
				if (state == State.Freed)
					freed++;
				if (state == State.InUse || s.Idle < Wait)
					continue; // drawn, or wanted again meanwhile: its mesh is then loaded again from the file
				if (state == State.NotLoaded && ++s.Misses < MaxMisses)
					continue; // the renderer may not have got to it yet
				Bodies.Discard(s.Path, deleteFile: true);
				s_shapes.Remove(s);
			}
			if (freed > 0)
				MyLog.Default.WriteLine("CharacterCreator: freed " + freed + " slider shape(s) in the renderer, " + s_shapes.Count + " left");
		}

		static void RendererFailed(Exception e)
		{
			s_rendererOff = true;
			MyLog.Default.WriteLine("CharacterCreator: can't free meshes in the renderer, slider shapes stay in graphics memory until the game closes: " + e);
		}

		/// <summary>
		/// The renderer's own functions, internal ones included. Its queue for work between two frames is where it
		/// touches its mesh tables itself, with no drawing job running.
		/// </summary>
		static class Renderer
		{
			static readonly Type s_render = AccessTools.TypeByName("VRageRender.MyRender11");
			static readonly Type s_meshes = AccessTools.TypeByName("VRageRender.MyMeshes");
			static readonly Type s_renderable = AccessTools.TypeByName("VRage.Render11.Scene.Components.MyRenderableComponent");

			static readonly Action<Action> s_enqueue = Get<Action<Action>>(AccessTools.Method(s_render, "EnqueueUpdate"));
			static readonly Func<object> s_openBatch = Get<Func<object>>(AccessTools.PropertyGetter(s_render, "DeferStateChangeBatch"));
			static readonly Action<MyStringId> s_remove = Get<Action<MyStringId>>(AccessTools.Method(s_meshes, "RemoveMesh", new[] { typeof(MyStringId) }));
			static readonly Func<HashSetReader<MyActor>> s_actors =
				Get<Func<HashSetReader<MyActor>>>(AccessTools.Method(AccessTools.TypeByName("VRage.Render11.Scene.MyActorFactory"), "GetAll"));
			static readonly Func<MyActor, object> s_renderableOf =
				Get<Func<MyActor, object>>(AccessTools.Method(AccessTools.TypeByName("VRage.Render11.Scene.ActorExtensions"), "GetRenderable"));
			static readonly AccessTools.FieldRef<object, MeshId> s_mesh = AccessTools.FieldRefAccess<MeshId>(s_renderable, "m_mesh");
			static readonly Dictionary<MyStringId, MeshId> s_loaded =
				(Dictionary<MyStringId, MeshId>)AccessTools.Field(s_meshes, "MeshNameIndex").GetValue(null);

			public static void Enqueue(Action action) => s_enqueue(action);

			public static void Free(Shape[] shapes, State[] states)
			{
				// Meshes loaded a moment ago still wait to be copied to the graphics card: next time.
				if (s_openBatch() != null)
					return;
				HashSet<MeshId> drawn = null;
				for (int i = 0; i < shapes.Length; i++)
				{
					if (!MyStringId.TryGet(shapes[i].Path, out MyStringId name) || !s_loaded.TryGetValue(name, out MeshId mesh))
					{
						states[i] = State.NotLoaded;
						continue;
					}
					if (drawn == null)
						drawn = Drawn();
					if (drawn.Contains(mesh))
						continue;
					s_remove(name);
					states[i] = State.Freed;
				}
			}

			static T Get<T>(System.Reflection.MethodInfo method)
				where T : Delegate => (T)Delegate.CreateDelegate(typeof(T), method);

			static HashSet<MeshId> Drawn()
			{
				var meshes = new HashSet<MeshId>(MeshId.Comparer);
				foreach (MyActor actor in s_actors())
				{
					object renderable = s_renderableOf(actor);
					if (renderable != null)
						meshes.Add(s_mesh(renderable));
				}
				return meshes;
			}
		}

		sealed class Shape
		{
			public string Path;
			public int Idle;
			public int Misses;
		}

		sealed class Question
		{
			public Shape[] Shapes;
			public State[] States;
			public Exception Error;
			public volatile bool Answered;
		}
	}
}
