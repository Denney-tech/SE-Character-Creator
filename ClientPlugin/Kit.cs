using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace CharacterCreator
{
	/// <summary>
	/// One body kit: a template model (Template.mwm), its shape data (Shapes.ccs) and what it is painted from (Look.xml,
	/// optional) in a folder of a mod, &lt;mod&gt;\CharacterCreator\&lt;kit&gt;\. The template's textures resolve against the mod's root, as the game resolves a
	/// mod model's. Loaded once and shared; read-only after loading.
	/// </summary>
	public sealed class Kit
	{
		public const string TemplateFile = "Template.mwm";
		public const string ShapesFile = "Shapes.ccs";

		static readonly Dictionary<string, Kit> s_kits = new Dictionary<string, Kit>(StringComparer.OrdinalIgnoreCase);

		readonly WeakReference<Cage> m_cage = new WeakReference<Cage>(null);

		Kit(string name, string folder, string modRoot, Shapes shapes, Look look, string order, string stamp)
		{
			Name = name;
			Folder = folder;
			ModRoot = modRoot;
			Shapes = shapes;
			Look = look;
			Order = order;
			Stamp = stamp;
		}

		public string Name { get; }

		public string Folder { get; }

		/// <summary>Where the template's relative texture paths start.</summary>
		public string ModRoot { get; }

		public Shapes Shapes { get; }

		public Look Look { get; }

		/// <summary>Stands for the order of its vertices, which add-ons and clothes are made for.</summary>
		public string Order { get; }

		/// <summary>Changes whenever either file does, so a cached bake from older files is never reused.</summary>
		public string Stamp { get; }

		/// <summary>What its clothes are tied to, read when first asked for; dropped again when memory runs short.</summary>
		public Cage Cage
		{
			get
			{
				lock (m_cage)
				{
					if (!m_cage.TryGetTarget(out Cage cage))
						m_cage.SetTarget(cage = Cage.Load(Path.Combine(Folder, Cage.FileName)));
					return cage;
				}
			}
		}

		/// <summary>For the cache names of bakes with clothes, the only ones the cage has a part in.</summary>
		public string CageStamp => StampOf(new[] { Path.Combine(Folder, Cage.FileName) });

		public string TemplatePath => Path.Combine(Folder, TemplateFile);

		/// <summary>
		/// The kit in a folder, loaded on first use with the styles these mods add (see AddOns). Throws when it is missing or
		/// unreadable.
		/// </summary>
		public static Kit Open(string folder, string modRoot, IEnumerable<string> addOns = null)
		{
			string key = Path.GetFullPath(folder);
			lock (s_kits)
			{
				if (s_kits.TryGetValue(key, out Kit kit))
					return kit;
				string template = Path.Combine(key, TemplateFile);
				string shapes = Path.Combine(key, ShapesFile);
				if (!File.Exists(template) || !File.Exists(shapes))
					throw new FileNotFoundException("no body kit in " + key + " (needs " + TemplateFile + " and " + ShapesFile + ")");
				Look look = Look.Load(key);
				Shapes shape = Shapes.Load(shapes);
				string order = Hash(string.Join(" ", shape.Source));
				if (addOns != null)
					AddOns.Join(look, Path.GetFileName(key), order, addOns);
				var files = new List<string>(look.Files) { template, shapes };
				kit = new Kit(Path.GetFileName(key), key, Path.GetFullPath(modRoot), shape, look, order, StampOf(files));
				s_kits.Add(key, kit);
				return kit;
			}
		}

		/// <summary>Drops every loaded kit; the next Open reads the files again.</summary>
		public static void Reset()
		{
			lock (s_kits)
				s_kits.Clear();
		}

		/// <summary>A 64-bit FNV-1a hash of the text as 16 hex digits: a cache key, not a security measure.</summary>
		public static string Hash(string text)
		{
			ulong h = 14695981039346656037UL;
			foreach (byte b in Encoding.UTF8.GetBytes(text))
			{
				h ^= b;
				h *= 1099511628211UL;
			}
			return h.ToString("x16", System.Globalization.CultureInfo.InvariantCulture);
		}

		/// <summary>The shape or look control of that name, or null.</summary>
		public Shapes.Control Find(string name) => Shapes.Find(name) ?? Look.Find(name);

		static string StampOf(IEnumerable<string> files)
		{
			var text = new StringBuilder();
			foreach (string f in files)
			{
				var info = new FileInfo(f);
				text.Append(info.Name).Append('/').Append(info.Length).Append('/').Append(info.LastWriteTimeUtc.Ticks).Append(';');
			}
			return Hash(text.ToString());
		}
	}
}
