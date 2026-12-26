module FSharpLintAnalyzerShim.LintAnalyzer

open System.Collections.Concurrent
open System.IO
open System.Reflection
open System.Security.Cryptography
open System.Runtime.CompilerServices
open System.Text.Json
open Microsoft.FSharp.Reflection
open FSharp.Analyzers.SDK
open FSharp.Compiler.Text
open FSharpLint.Application
open FSharpLint.Framework.Suggestion

[<assembly: InternalsVisibleTo("FSharpLintAnalyzerShim.Tests")>]
do ()

/// The FCS major.minor line this shim is compiled against (see fsproj FCS pin).
/// FSharpLint.Core's AST-typed surface is binary-coupled to this line, so an
/// analyzer host loading a different FCS minor version cannot run the shim.
let internal expectedFcsMajorMinor = (43, 12)

/// Pure check: given the FCS assembly version a host actually loaded, return the
/// diagnostics to surface when its major.minor differs from the line the shim was
/// built against (empty when compatible). A single `FL0000` Warning naming both
/// versions turns an otherwise-cryptic type-load / MissingMethod failure deep
/// inside linting into an actionable message. Kept pure so both branches are
/// unit-testable without loading a second FCS.
let internal fcsCompatibilityMessages (loaded: System.Version) : Message list =
    let expectedMajor, expectedMinor = expectedFcsMajorMinor

    if loaded.Major = expectedMajor && loaded.Minor = expectedMinor then
        []
    else
        let message =
            $"FSharpLintAnalyzerShim was built against FSharp.Compiler.Service "
            + $"{expectedMajor}.{expectedMinor}.x but the analyzer host loaded "
            + $"{loaded.Major}.{loaded.Minor}.{loaded.Build}. The shim's rule engine "
            + "is binary-coupled to its FCS line and cannot run under a different one. "
            + "Use an analyzer host on the FCS "
            + $"{expectedMajor}.{expectedMinor} line, or rebuild the shim against the host's FCS."

        [ { Type = "FSharpLint.HostIncompatible"
            Message = message
            Code = "FL0000"
            Severity = Severity.Warning
            Range = Range.range0
            Fixes = [] } ]

/// Strip stack-trace frames from an exception string, keeping the type/message lines.
let private exceptionSummary (err: string) : string =
    err.Split('\n')
    |> Array.takeWhile (fun line -> not (line.TrimStart().StartsWith("at ")))
    // Seq.map, not the inline Array.map, whose null-array guard can never fire here.
    |> Seq.map (fun line -> line.Trim())
    |> String.concat " "

/// Diagnostic emitted when a discovered fsharplint.json cannot be parsed.
let private configErrorMessage (configPath: string) (err: string) : Message =
    { Type = "FSharpLint.ConfigError"
      Message =
        $"Failed to load lint configuration from {configPath}: {exceptionSummary err} "
        + "Linting continued with FSharpLint's default configuration."
      Code = "FL0000"
      Severity = Severity.Warning
      Range = Range.range0
      Fixes = [] }

/// FSharpLint's built-in default configuration, used when no fsharplint.json exists
/// in the hierarchy or the discovered one can't be parsed.
let private defaultConfigParam () : ConfigurationParam =
    match Lint.getConfig ConfigurationParam.Default with
    | Ok config -> ConfigurationParam.Configuration config
    | Error _ -> ConfigurationParam.Default

/// The configuration record FSharpLint deserializes an fsharplint.json into.
type private LintConfiguration = FSharpLint.Framework.Configuration.Configuration

/// The JSON keys FSharpLint binds in an object it deserializes into `target`, each with
/// the type of its value. FSharpLint reads its records with System.Text.Json's camel-case
/// policy and matches names exactly.
let private boundKeys (target: System.Type) : Map<string, System.Type> =
    FSharpType.GetRecordFields target
    |> Seq.map (fun field ->
        // An optional setting is an `option`, the only generic type a field has.
        let valueType =
            if field.PropertyType.IsGenericType then
                field.PropertyType.GetGenericArguments().[0]
            else
                field.PropertyType

        JsonNamingPolicy.CamelCase.ConvertName field.Name, valueType)
    |> Map.ofSeq

let private rootKeys = lazy (boundKeys typeof<LintConfiguration>)

/// The rules an fsharplint.json can configure at its root.
let private ruleNames =
    lazy
        (rootKeys.Value
         |> Map.filter (fun _ valueType ->
             valueType.IsGenericType
             && valueType.GetGenericTypeDefinition() = typedefof<FSharpLint.Framework.Configuration.RuleConfig<_>>)
         |> Map.keys
         |> Set.ofSeq)

/// A key of an fsharplint.json that FSharpLint's loader binds to nothing and drops
/// without a word: its dotted path, and the known rules configured somewhere under it,
/// which therefore never run.
type private UnboundKey =
    { Path: string; LostRules: string list }

let rec private rulesUnder (element: JsonElement) : string list =
    match element.ValueKind with
    | JsonValueKind.Object ->
        element.EnumerateObject()
        |> List.ofSeq
        |> List.collect (fun property ->
            if ruleNames.Value.Contains property.Name then
                [ property.Name ]
            else
                rulesUnder property.Value)
    | _ -> []

/// Walks the file's JSON against the record types FSharpLint deserializes it into, so
/// it lists exactly what the loader ignores. A key starting with `_` is an annotation
/// (`"_comment": "..."`), meant to be ignored.
let rec private unboundKeys (parentPath: string) (target: System.Type) (element: JsonElement) : UnboundKey list =
    if element.ValueKind = JsonValueKind.Object && FSharpType.IsRecord target then
        let bound = boundKeys target

        element.EnumerateObject()
        |> List.ofSeq
        |> List.collect (fun property ->
            let path = parentPath + property.Name

            match bound.TryFind property.Name with
            | Some valueType -> unboundKeys $"{path}." valueType property.Value
            | None when property.Name.StartsWith '_' -> []
            | None ->
                [ { Path = path
                    LostRules = rulesUnder property.Value } ])
    else
        // Not a record (a list, an enum, a number): the loader converts it as a whole.
        []

let private unboundKeyMessage (configPath: string) (key: UnboundKey) : Message =
    let consequence =
        match key.LostRules with
        | [] -> "FSharpLint ignores it."
        | rules ->
            let names = rules |> String.concat ", "

            $"FSharpLint ignores it, and these rules under it never run: {names}. "
            + "Configure each rule at the root of the file."

    { Type = "FSharpLint.UnboundConfigKey"
      Message = $"\"{key.Path}\" in {configPath} matches no FSharpLint rule or setting. {consequence}"
      Code = "FL0000"
      Severity = Severity.Warning
      Range = Range.range0
      Fixes = [] }

/// The SHA-256 of an fsharplint.json's text, as upper-case hex.
type internal ConfigDigest = ConfigDigest of string

/// A parsed fsharplint.json (plus any config-load diagnostics) and the digest of the
/// text it was parsed from.
type internal LoadedConfig =
    { Digest: ConfigDigest
      Loaded: ConfigurationParam * Message list }

/// Parsed configs by fsharplint.json path, each served only while the file's text
/// still hash to its digest. A long-lived host (an analyzer daemon) outlives edits to
/// the file, so a cache keyed on a location alone would keep serving rules from a
/// config that no longer exists. One entry per path: an edit replaces it.
let internal loadedConfigs = ConcurrentDictionary<string, LoadedConfig>()

/// The config used when no fsharplint.json exists anywhere above a file.
let private noConfigFile = lazy (defaultConfigParam (), [])

/// The nearest fsharplint.json at or above `dir`. Walked on every lookup (one
/// File.Exists per ancestor), so a config added nearer a file is found by the next lookup.
let rec private nearestConfigFile (dir: DirectoryInfo) : string option =
    let candidate = Path.Combine(dir.FullName, "fsharplint.json")

    if File.Exists candidate then Some candidate
    elif isNull dir.Parent then None
    else nearestConfigFile dir.Parent

/// Parse the text of the fsharplint.json at `configPath`. A malformed config yields a
/// clear FL0000 diagnostic naming the file plus the default configuration, so linting
/// still proceeds; a key FSharpLint binds to nothing yields one naming the key.
let private parseConfig (configPath: string) (text: string) : ConfigurationParam * Message list =
    let parsed =
        try
            Ok(FSharpLint.Framework.Configuration.parseConfig text)
        with ex ->
            Error(ex.ToString())

    match parsed with
    | Ok config ->
        ConfigurationParam.Configuration config,
        JsonSerializer.Deserialize<JsonElement> text
        |> unboundKeys "" typeof<LintConfiguration>
        |> List.map (unboundKeyMessage configPath)
    | Error err -> defaultConfigParam (), [ configErrorMessage configPath err ]

/// The config for `filePath`: that of the nearest fsharplint.json above it, re-parsed
/// whenever the file's text changes (a malformed one included, so a fix takes effect
/// without a restart), or FSharpLint's default when there is none.
let internal getConfigParam (filePath: string) : ConfigurationParam * Message list =
    match nearestConfigFile (FileInfo(Path.GetFullPath filePath).Directory) with
    | None -> noConfigFile.Value
    | Some configPath ->
        // Read once, so the digest is always that of the text parsed.
        let text = File.ReadAllText configPath

        let digest =
            ConfigDigest(System.Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes text)))

        match loadedConfigs.TryGetValue configPath with
        | true, cached when cached.Digest = digest -> cached.Loaded
        | _ ->
            let loaded = parseConfig configPath text
            loadedConfigs.[configPath] <- { Digest = digest; Loaded = loaded }
            loaded

/// True when the config's `ignoreFiles` excludes `filePath`, decided by FSharpLint's
/// own matcher. FSharpLint applies `ignoreFiles` only when it enumerates a project
/// itself; `lintParsedFile`, which this shim calls per file, never consults it.
let internal isIgnoredFile (configParam: ConfigurationParam) (filePath: string) : bool =
    match configParam with
    | ConfigurationParam.Configuration config ->
        match config.ignoreFiles with
        | Some globs ->
            // List.map, not the inline Array.map: the latter inlines a null-array guard
            // here that can never fire (the parser yields None, not Some null).
            let parsed =
                globs
                |> Array.toList
                |> List.map FSharpLint.Framework.Configuration.IgnoreFiles.parseIgnorePath

            FSharpLint.Framework.Configuration.IgnoreFiles.shouldFileBeIgnored parsed (Path.GetFullPath filePath)
        | None -> false
    | _ -> false

/// Map a FSharpLint SuggestedFix to an Analyzer SDK Fix.
let internal mapFix (suggestedFix: SuggestedFix) : Fix =
    { FromRange = suggestedFix.FromRange
      FromText = suggestedFix.FromText
      ToText = suggestedFix.ToText }

/// Map a FSharpLint LintWarning to an Analyzer SDK Message.
let internal mapWarning (warning: LintWarning) : Message =
    let fixes =
        match warning.Details.SuggestedFix with
        | Some lazySuggestion ->
            match lazySuggestion.Value with
            | Some fix -> [ mapFix fix ]
            | None -> []
        | None -> []

    { Type = warning.RuleName
      Message = warning.Details.Message
      Code = warning.RuleIdentifier
      Severity = Severity.Warning
      Range = warning.Details.Range
      Fixes = fixes }

/// Internal lint failures (LintResult.Failure and recovered exceptions) surface as
/// Warning, not Info: CI analyzer hosts suppress Info/Hint diagnostics, which would
/// silently hide a degraded lint run. Error is reserved by convention for
/// build-failing diagnostics, which a recoverable internal failure is not.
let private makeErrorMessage (typeName: string) (message: string) : Message =
    { Type = typeName
      Message = message
      Code = "FL0000"
      Severity = Severity.Warning
      Range = Range.range0
      Fixes = [] }

/// Logs which FSharpLint.Core this process bound, on the first call only. A host can
/// bundle its own copy beside the shim's, so the one in use is not the one a pin names.
let internal loadedCoreLogger (log: string -> unit) : unit -> unit =
    let logged =
        lazy
            (let core = typeof<LintConfiguration>.Assembly

             let version =
                 core.GetCustomAttribute<AssemblyInformationalVersionAttribute>().InformationalVersion

             log $"FSharpLintAnalyzerShim: using FSharpLint.Core {version} from {core.Location}")

    logged.Force

/// To stderr: the analyzer SDK hands an analyzer no logger, and a finding would turn a
/// clean run red.
let private logLoadedCore = loadedCoreLogger System.Console.Error.WriteLine

/// Analyzer body, parameterised over the FCS version the host actually loaded so
/// the host-incompatibility guard is unit-testable (a test can't load a second,
/// mismatching FCS into this process). `lintAnalyzer` supplies the live version.
let internal lintAnalyzerForFcs (loadedFcs: System.Version) : Analyzer<CliContext> =
    fun (context: CliContext) ->
        async {
            logLoadedCore ()

            match fcsCompatibilityMessages loadedFcs with
            | (_ :: _) as hostIncompatible ->
                // The host loaded an FCS minor version the shim can't bind against.
                // Emit one clear diagnostic instead of crashing inside FSharpLint.
                return hostIncompatible
            | [] ->

                let configParam, configDiagnostics = getConfigParam context.FileName

                if isIgnoredFile configParam context.FileName then
                    return configDiagnostics
                else

                    let parsedFileInfo: Lint.ParsedFileInformation =
                        { Ast = context.ParseFileResults.ParseTree
                          Source = context.SourceText.ToString()
                          TypeCheckResults = Some context.CheckFileResults
                          ProjectCheckResults = Some context.CheckProjectResults }

                    let mutable lintException: exn option = None

                    let optionalParams =
                        { Lint.OptionalLintParameters.Default with
                            Configuration = configParam
                            ReportLinterProgress =
                                Some(fun progress ->
                                    match progress with
                                    | Lint.ProjectProgress.Failed(_, ex) -> lintException <- Some ex
                                    | _ -> ()) }

                    match Lint.lintParsedFile optionalParams parsedFileInfo context.FileName with
                    | LintResult.Success warnings ->
                        match lintException with
                        | Some ex ->
                            // lintParsedFile swallows exceptions via ReportLinterProgress(Failed);
                            // surface them so they're not silently lost.
                            return
                                configDiagnostics
                                @ (warnings |> List.map mapWarning)
                                @ [ makeErrorMessage
                                        "FSharpLint.InternalError"
                                        $"FSharpLint internal error: {ex.GetType().Name}: {ex.Message}" ]
                        | None -> return configDiagnostics @ (warnings |> List.map mapWarning)
                    | LintResult.Failure failure ->
                        return configDiagnostics @ [ makeErrorMessage "FSharpLint.Error" failure.Description ]
        }

[<CliAnalyzer("FSharpLint", "All FSharpLint rules via FSharp.Analyzers.SDK")>]
let lintAnalyzer: Analyzer<CliContext> =
    lintAnalyzerForFcs (typeof<range>.Assembly.GetName().Version)
