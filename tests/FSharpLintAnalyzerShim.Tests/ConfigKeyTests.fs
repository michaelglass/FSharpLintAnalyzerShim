/// Keys of an fsharplint.json that FSharpLint's loader drops without a word.
/// In the SharedLintState collection: mutates the shim's module-level loadedConfigs.
[<Xunit.Collection("SharedLintState")>]
module FSharpLintAnalyzerShim.Tests.ConfigKeyTests

open System
open System.IO
open System.Reflection
open Xunit
open Swensen.Unquote
open FSharp.Analyzers.SDK
open FSharpLintAnalyzerShim.LintAnalyzer

/// The diagnostics the shim reports for a file under an fsharplint.json holding `json`,
/// with the path of that fsharplint.json.
let private diagnosticsFor (json: string) : string * Message list =
    let directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory directory |> ignore

    try
        let configPath = Path.Combine(directory, "fsharplint.json")
        File.WriteAllText(configPath, json)
        loadedConfigs.Clear()
        configPath, snd (getConfigParam (Path.Combine(directory, "Test.fs")))
    finally
        loadedConfigs.Clear()
        Directory.Delete(directory, true)

let private messagesFor (json: string) : string list =
    diagnosticsFor json |> snd |> List.map (fun diagnostic -> diagnostic.Message)

[<Fact>]
let ``a misspelled rule key gives a warning naming the key and the file`` () =
    let configPath, diagnostics =
        diagnosticsFor """{ "interfaceNams": { "enabled": true } }"""

    match diagnostics with
    | [ diagnostic ] ->
        test <@ diagnostic.Type = "FSharpLint.UnboundConfigKey" @>
        test <@ diagnostic.Code = "FL0000" @>
        test <@ diagnostic.Severity = Severity.Warning @>
        test <@ diagnostic.Message.Contains "\"interfaceNams\"" @>
        test <@ diagnostic.Message.Contains configPath @>
    | other -> failwith $"expected exactly one unbound-key diagnostic, got %A{other}"

[<Fact>]
let ``known rules wrapped in a group that binds nothing are named with the group's key`` () =
    let messages =
        messagesFor
            """{ "typography": { "enabled": true, "config": {
                   "maxLinesInFile": { "enabled": true }, "noTabCharacters": { "enabled": true } } } }"""

    match messages with
    | [ enabled; config ] ->
        test <@ enabled.Contains "\"typography.enabled\"" @>
        test <@ config.Contains "\"typography.config\"" @>
        test <@ config.Contains "maxLinesInFile, noTabCharacters" @>
    | other -> failwith $"expected one diagnostic per unbound key, got %A{other}"

[<Fact>]
let ``a misspelled setting of a known rule is named by its path`` () =
    let messages =
        messagesFor """{ "nestedStatements": { "enabled": true, "config": { "depth": 8, "dept": 4 } } }"""

    match messages with
    | [ message ] -> test <@ message.Contains "\"nestedStatements.config.dept\"" @>
    | other -> failwith $"expected exactly one unbound-key diagnostic, got %A{other}"

[<Fact>]
let ``a rule key in the wrong case is unbound, as FSharpLint matches names exactly`` () =
    test <@ messagesFor """{ "InterfaceNames": { "enabled": true } }""" |> List.length = 1 @>

[<Fact>]
let ``a deprecated group whose rules FSharpLint still binds gives no diagnostic`` () =
    test <@ List.isEmpty (messagesFor """{ "typography": { "noTabCharacters": { "enabled": true } } }""") @>

/// The keys and settings of a large production config: every rule at the root, with
/// `_comment` annotations.
[<Fact>]
let ``a config with every rule at the root and _comment annotations gives no diagnostic`` () =
    let json =
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "root-shaped-fsharplint.json"))

    test <@ json.Contains "\"_comment\"" @>
    test <@ List.isEmpty (messagesFor json) @>

/// The check re-states FSharpLint's naming policy, so this pins that the two agree:
/// FSharpLint's own default config names every rule and setting it has.
[<Fact>]
let ``FSharpLint's own default config gives no diagnostic`` () =
    let core = typeof<FSharpLint.Framework.Configuration.Configuration>.Assembly

    let resource =
        core.GetManifestResourceNames()
        |> Array.find (fun name -> name.EndsWith "fsharplint.json")

    use reader = new StreamReader(core.GetManifestResourceStream resource)
    test <@ List.isEmpty (messagesFor (reader.ReadToEnd())) @>

[<Fact>]
let ``the FSharpLint.Core in use is logged once, with its version and location`` () =
    let lines = ResizeArray<string>()
    let logLoadedCore = loadedCoreLogger lines.Add

    logLoadedCore ()
    logLoadedCore ()

    let core = typeof<FSharpLint.Framework.Configuration.Configuration>.Assembly

    let version =
        core.GetCustomAttribute<AssemblyInformationalVersionAttribute>().InformationalVersion

    test <@ List.ofSeq lines = [ $"FSharpLintAnalyzerShim: using FSharpLint.Core {version} from {core.Location}" ] @>
