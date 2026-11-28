using AssetsTools.NET;
using AssetsTools.NET.Extra;
using System.CommandLine;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace TypeTreeConversion;

public static class Program
{
	public static event Action<FieldConverterRegistry>? RegisterFieldConverters;
	public static event Action<TypeTreeReplacerRegistry>? RegisterTypeTreeReplacers;

	static int Main(string[] args)
	{
		RootCommand rootCommand = new() { Description = "TypeTree Conversion" };

		Option<FileInfo?> inputOption = new("--input", "-i") { Description = "The input SerializedFile with non-standard type trees." };
		Option<FileInfo?> outputOption = new("--output", "-o") { Description = "The output SerializedFile with global Unity type trees." };
		Option<FileInfo?> typeTreeOption = new("--type-tree") { Description = "The type tree json for the input file." };
		Option<FileInfo?> tpkOption = new("--tpk") { Description = "The tpk file, available at https://github.com/AssetRipper/Tpk" };
		Option<List<FileInfo?>?> pluginOption = new("--plugin") { Description = "A plugin to be loaded." };
		rootCommand.Add(inputOption);
		rootCommand.Add(outputOption);
		rootCommand.Add(typeTreeOption);
		rootCommand.Add(tpkOption);
		rootCommand.Add(pluginOption);

		rootCommand.SetAction(parseResult =>
		{
			FileInfo? input = parseResult.GetValue(inputOption);
			FileInfo? output = parseResult.GetValue(outputOption);
			FileInfo? typeTree = parseResult.GetValue(typeTreeOption);
			FileInfo? tpk = parseResult.GetValue(tpkOption);
			List<FileInfo?>? pluginList = parseResult.GetValue(pluginOption);
			ValidateArguments(input, output, typeTree, tpk, pluginList);
			LoadPlugins(pluginList);
			Run(input.FullName, output.FullName, typeTree.FullName, tpk.FullName);
		});

		return rootCommand.Parse(args).Invoke(new InvocationConfiguration
		{
#if DEBUG
			EnableDefaultExceptionHandler = false,
#endif
		});
	}

	private static void Run(string inputPath, string outputPath, string typeTreePath, string tpkPath)
	{
		AssetsManager manager = new();
		manager.LoadClassPackage(new MemoryStream(TpkCreator.ConvertJsonToTpk(typeTreePath)));
		AssetsFileInstance file = manager.LoadAssetsFile(inputPath, false);
		ClassDatabaseFile sourceClassDatabase = manager.LoadClassDatabaseFromPackage(file.file.Metadata.UnityVersion);
		SerializeFile serializeFile = new(file, manager);

		ClassPackageFile tpk = new();
		tpk.Read(tpkPath);
		ClassDatabaseFile destinationClassDatabase = tpk.GetClassDatabase(file.file.Metadata.UnityVersion);

		FieldConverterRegistry registry = new(sourceClassDatabase, destinationClassDatabase);
		RegisterFieldConverters?.Invoke(registry);

		foreach (UnityAsset asset in serializeFile.Assets)
		{
			FieldConverter converter = registry.GetConverter(asset.TypeID);
			converter.Convert(asset);
		}

		TypeTreeReplacerRegistry replacerRegistry = new(sourceClassDatabase, destinationClassDatabase);
		RegisterTypeTreeReplacers?.Invoke(replacerRegistry);

		for (int i = 0; i < file.file.Metadata.TypeTreeTypes.Count; i++)
		{
			TypeTreeType original = file.file.Metadata.TypeTreeTypes[i];
			TypeTreeReplacer replacer = replacerRegistry.GetReplacer(original.TypeId);
			file.file.Metadata.TypeTreeTypes[i] = replacer.Replace(original);
		}

		file.Write(outputPath);

		Console.WriteLine("Done!");
	}

	private static void LoadPlugins(List<FileInfo?>? pluginList)
	{
		if (pluginList is not null)
		{
			foreach (FileInfo? plugin in pluginList)
			{
				Assembly assembly = Assembly.LoadFrom(plugin!.FullName);
				foreach (RegisterPluginAttribute attribute in assembly.GetCustomAttributes<RegisterPluginAttribute>())
				{
					attribute.CreateInstance();
				}
			}
		}
	}

	private static void ValidateArguments([NotNull] FileInfo? input, [NotNull] FileInfo? output, [NotNull] FileInfo? typeTree, [NotNull] FileInfo? tpk, List<FileInfo?>? pluginList)
	{
		ArgumentNullException.ThrowIfNull(input);
		ArgumentNullException.ThrowIfNull(output);
		ArgumentNullException.ThrowIfNull(typeTree);
		ArgumentNullException.ThrowIfNull(tpk);
		ThrowIfNotExists(input);
		ThrowIfNotExists(typeTree);
		ThrowIfNotExists(tpk);
		if (pluginList is not null)
		{
			foreach (FileInfo? plugin in pluginList)
			{
				ArgumentNullException.ThrowIfNull(plugin);
				ThrowIfNotExists(plugin);
			}
		}
	}

	private static void ThrowIfNotExists(FileInfo file, [CallerArgumentExpression(nameof(file))] string? paramName = null)
	{
		if (!file.Exists)
		{
			throw new ArgumentException($"File {file.FullName} does not exist.", paramName);
		}
	}

	private static void Write(this AssetsFileInstance file, string path)
	{
		using FileStream stream = File.Create(path);
		AssetsFileWriter writer = new(stream);
		file.file.Write(writer);
	}
}
