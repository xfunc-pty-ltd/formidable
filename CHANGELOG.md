# Changelog

All notable changes to this project are documented in this file.

The format is based on [Keep a Changelog 1.1.0](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/).

## [3.4.0] - 2026-12-14

### Added

- *(blazor)* Add Forget for fields the app emptied in code ([83545ec](https://github.com/xfunc-pty-ltd/formidable/commit/83545ecb2f0f46d9fb5c624b4a6f2759e1cfe35b))
- *(sample)* Forget a dependent answer when its parent changes ([3a7a14e](https://github.com/xfunc-pty-ltd/formidable/commit/3a7a14e24a123e48819e4d2d52480c696916fab0))

### Fixed

- *(deps)* Raise the net10.0 Blazor floor to 10.0.16 ([df0a432](https://github.com/xfunc-pty-ltd/formidable/commit/df0a4322e6ac6fe65721a4d3f1ba418f73b4565f))

### Documentation

- Teach Forget for a field emptied in code ([450d565](https://github.com/xfunc-pty-ltd/formidable/commit/450d565f53791359422933bdc04ffec234f6c80e))

## [3.3.0] - 2026-11-18

### Added

- *(core)* Check validators using DependentRules rule by rule ([347903e](https://github.com/xfunc-pty-ltd/formidable/commit/347903eee65dc4b20d6e849c9db8aff85f5d1d0f))
- *(build)* Ship a net11.0 build of each package beside net10.0 ([d494c23](https://github.com/xfunc-pty-ltd/formidable/commit/d494c2300be9892a903ae41b89a467a086606c13))
- *(blazor)* Show Blazor's own async checks on every input on .NET 11 ([16230e7](https://github.com/xfunc-pty-ltd/formidable/commit/16230e7aa2bf28f5d8bc5aeb18ed4ebd7add2c78))
- *(blazor)* Answer EditForm's own validation in attach mode on .NET 11 ([5e93448](https://github.com/xfunc-pty-ltd/formidable/commit/5e934488a8326bd1a57fd858790d38f2caa749f9))

### Fixed

- *(blazor)* Count a list that refuses a second walk as holding no rows ([7e6c998](https://github.com/xfunc-pty-ltd/formidable/commit/7e6c99845792119ba5deb5d156f7bd6493219f74))
- *(blazor)* Re-check after a reply when a submit or load is cancelled ([6f23f26](https://github.com/xfunc-pty-ltd/formidable/commit/6f23f26de840f97833f7a484ce51731b23ca8354))
- *(blazor)* Keep IsFormValid current after a load that ends unanswered ([5175139](https://github.com/xfunc-pty-ltd/formidable/commit/51751390b072bb4d087e01b6c2e512f28e83d1cb))
- *(blazor)* Answer IsFormValid after back-to-back unanswered checks ([89833be](https://github.com/xfunc-pty-ltd/formidable/commit/89833be77e945728ee2cd1e6b49040d6acccaede))
- *(blazor)* Mark the right fields pending after a cancel callback edit ([a8e56d2](https://github.com/xfunc-pty-ltd/formidable/commit/a8e56d293932f6fa3fb576d50afc63cb24a2b004))
- *(blazor)* Stop a check that ran no rule standing in for IsFormValid ([c031e89](https://github.com/xfunc-pty-ltd/formidable/commit/c031e894c6f2b47439b7e94b8cae804c52ae3a8f))
- *(blazor)* Let a submit's checking follow rows added while it runs ([c29a195](https://github.com/xfunc-pty-ltd/formidable/commit/c29a1954ef650b000c9545aca4918a71b1ffe2ea))
- *(core)* Test the rule-level capability before a kept selection ([70f2667](https://github.com/xfunc-pty-ltd/formidable/commit/70f2667c7ff5dfa0deb5464971c02bedf67ff979))
- *(blazor)* Leave the form as it was when a server reply throws ([2532b0b](https://github.com/xfunc-pty-ltd/formidable/commit/2532b0bbf5a80150eaadd6884ba6af064546dfb9))
- *(core)* Run a delegating validator's ValidateAsync override in forms ([169df90](https://github.com/xfunc-pty-ltd/formidable/commit/169df906232c6657131331f84f38ee8c5db244b7))
- *(core)* Follow a replaced selector factory when checking rule by rule ([186e72c](https://github.com/xfunc-pty-ltd/formidable/commit/186e72c9484b36e8a39467b689189dea1239a6cf))
- *(blazor)* Count no rows for a collection whose count throws ([e3547be](https://github.com/xfunc-pty-ltd/formidable/commit/e3547beed996e8d1d0a222ba473cca4e15031ac2))
- *(blazor)* Keep a second reply from re-running a rule that throws ([be6c8b1](https://github.com/xfunc-pty-ltd/formidable/commit/be6c8b1c7b781a451b075ccb1bcbacd3e94eaacb))
- *(blazor)* Leave the form as it was when a reply's callback throws ([348c6e0](https://github.com/xfunc-pty-ltd/formidable/commit/348c6e018a57eb9c1e9f0cf4eca462be48460804))
- *(blazor)* Judge a running check by the profile it began with ([40326df](https://github.com/xfunc-pty-ltd/formidable/commit/40326df847125a41a58ba5099b876f6fc4d30b7c))
- *(blazor)* Skip attach focus moves on static renders or newer submits ([f7a154a](https://github.com/xfunc-pty-ltd/formidable/commit/f7a154aeafddd8612550ed75e23b9b9482af1810))

### Performance

- *(core)* Resolve a batch of paths with one walk per collection ([39cadf2](https://github.com/xfunc-pty-ltd/formidable/commit/39cadf2030b24cff2bac82e00f590c2a7dd063fc))
- *(blazor)* Resolve each report and declared set in one call ([331453d](https://github.com/xfunc-pty-ltd/formidable/commit/331453daadfcd94381e91ed6e31915f8be1d6a32))

### Documentation

- List the disposed-engine exception on the engine interface ([b0954ab](https://github.com/xfunc-pty-ltd/formidable/commit/b0954ab993b8d4fb3d1ba422b593ec584c43d7aa))
- Say what .NET 11 changes for static pages, tests and markup ([0c05dbc](https://github.com/xfunc-pty-ltd/formidable/commit/0c05dbc22d010cfa62fb78a374bd9c6dd04f407e))
- Count the render-cost measurement among a gated run's skips ([a99ee17](https://github.com/xfunc-pty-ltd/formidable/commit/a99ee171570d3bf1be3894650106d0664a506b4b))

## [3.2.1] - 2026-11-18

### Fixed

- *(sample)* Give content links the accent colour in dark mode ([dc16864](https://github.com/xfunc-pty-ltd/formidable/commit/dc168649c543dea9390ad05acf73519b732c46d2))
- *(core)* See a validator's overrides on the .NET 11 runtime ([c702dc5](https://github.com/xfunc-pty-ltd/formidable/commit/c702dc50c8500f9a20704eb99b9d3f9d95f2f1e6))

### Documentation

- Open the README with the form at work ([aba2bc7](https://github.com/xfunc-pty-ltd/formidable/commit/aba2bc74c94b72f7295b5e9554ef26f60247bf86))
- Show the form at work on the NuGet page ([ad42c4b](https://github.com/xfunc-pty-ltd/formidable/commit/ad42c4b778afcd21ddb7f990fb46280bf1d7c09a))
- Link the README's tour with its new end card ([f4273ef](https://github.com/xfunc-pty-ltd/formidable/commit/f4273ef44598bc437c776bedde6b77b9557eb2a9))

## [3.2.0] - 2026-11-04

### Added

- *(blazor)* Say whether a server-request mark is still current ([1310676](https://github.com/xfunc-pty-ltd/formidable/commit/131067650d59665bd092379f29bbfe6630ff16b2))
- *(sample)* Save and load a draft on the Workout page ([5560276](https://github.com/xfunc-pty-ltd/formidable/commit/5560276b0d4e801b996d9ef6a4e500e67470af94))

### Fixed

- *(core)* Name included rulesets in the empty-selection message ([b4d4aa5](https://github.com/xfunc-pty-ltd/formidable/commit/b4d4aa593497b00168ebf080ac2d120b884cdf82))
- *(blazor)* Name the form when a blocked submit's focus misses it ([5caaf0f](https://github.com/xfunc-pty-ltd/formidable/commit/5caaf0fcf0ccbddc1560b834ace5a22eddf21373))
- *(blazor)* Show a submit's checking only on fields its rules cover ([7b9e8e0](https://github.com/xfunc-pty-ltd/formidable/commit/7b9e8e017f7aa4e9b9581033549222ce671d1ade))
- *(blazor)* Keep a server reply when a field joins the form ([173558e](https://github.com/xfunc-pty-ltd/formidable/commit/173558eae23e181bf85a6bcafd67e44739d384f1))
- *(core)* Find an object row by walking a collection with no indexer ([ed3924f](https://github.com/xfunc-pty-ltd/formidable/commit/ed3924f50b4df6151c4c59fb35fb0a6a37398be7))
- *(sample)* Show Blazor's error UI when the sample fails ([9a45de8](https://github.com/xfunc-pty-ltd/formidable/commit/9a45de860cd9e4f33d85c5cd6e528af715183810))
- *(blazor)* Keep the submit flags up while a newer check overtakes ([ac855a4](https://github.com/xfunc-pty-ltd/formidable/commit/ac855a4d4519db58ee6a9ae602bf11e665c0f944))
- *(blazor)* Finish disposing an engine when a cancel callback throws ([92500be](https://github.com/xfunc-pty-ltd/formidable/commit/92500be1faabfabda82733f51ec0607f6134a858))
- *(sample)* Make Dietary notes a submit rule on the Workout page ([601b3b2](https://github.com/xfunc-pty-ltd/formidable/commit/601b3b25993c5746ee96645e2f6ad44047d43925))
- *(blazor)* Keep an outdated validity answer off IsFormValid ([c447803](https://github.com/xfunc-pty-ltd/formidable/commit/c447803d86a8e0690f73846a84d8383668f47c12))
- *(blazor)* Publish IsFormValid with the verdict that flipped it ([5820bc2](https://github.com/xfunc-pty-ltd/formidable/commit/5820bc29e0b21ac128d53e73a0f8d4046f0d3208))
- *(blazor)* Fire no OnInvalidSubmit for a submit a reset abandons ([3f1467d](https://github.com/xfunc-pty-ltd/formidable/commit/3f1467d57706f195d42f1521f9c518c526c239a4))
- *(core)* Run rules inside DependentRules on every form check ([ce27307](https://github.com/xfunc-pty-ltd/formidable/commit/ce27307dd5f57fbef840904e4332ae819fb26e4a))

### Performance

- *(blazor)* Run an async rule once per edit with TrackFormValidity on ([e8aa3fa](https://github.com/xfunc-pty-ltd/formidable/commit/e8aa3fa23ed18fe3a6485c7e37cab0991633c59c))
- *(blazor)* Read an enumerable-only collection once per load ([7cb66e7](https://github.com/xfunc-pty-ltd/formidable/commit/7cb66e7d559e4523abecac4348c3e29daaa4986e))
- *(blazor)* Row-key checks re-render wrappers only when a row may move ([598dc19](https://github.com/xfunc-pty-ltd/formidable/commit/598dc198afccb0bc5eb2781fe45862743d57ff85))

### Documentation

- Say which re-check a server reply starts ([d8ba8be](https://github.com/xfunc-pty-ltd/formidable/commit/d8ba8be03cb464490fff286480ad03296d07ac0d))
- State what a throwing handler does to attach mode on WebAssembly ([861454b](https://github.com/xfunc-pty-ltd/formidable/commit/861454be6356ddb5f2ac042247ad609893040224))
- Name the Edit lambda shape that breaks below C# 13 ([8d99b27](https://github.com/xfunc-pty-ltd/formidable/commit/8d99b27ac2ebde5891b1e6f2f1d9e69ac2a0665e))
- Define the terms readers met before their definitions ([06f1eac](https://github.com/xfunc-pty-ltd/formidable/commit/06f1eacf6e0a39b5e9a1cfddf51abb0265090494))
- Define reference-page terms at first use ([82d0277](https://github.com/xfunc-pty-ltd/formidable/commit/82d0277199b6ed008fe9b2692ecf9ab1368a4dee))

## [3.1.0] - 2026-10-17

### Added

- *(blazor)* Say which fields a state change moved ([4a58ca2](https://github.com/xfunc-pty-ltd/formidable/commit/4a58ca28df6c2fcfeaa36d176abc6d6b37a3c709))

### Fixed

- *(blazor)* Stop a shape change under the form redrawing the form ([bb7898e](https://github.com/xfunc-pty-ltd/formidable/commit/bb7898e79d04bcaadfb6d2a845d196bff82e502e))
- *(blazor)* Let VerifyRowKeys pass a keyed row the same batch rebuilds ([89a6529](https://github.com/xfunc-pty-ltd/formidable/commit/89a6529d3cbe359070ba15a21262205489100b79))
- *(blazor)* Keep a held green across an inline read at a first touch ([bc7f741](https://github.com/xfunc-pty-ltd/formidable/commit/bc7f7410eb23ee7d4b814f3999b1660d42847092))
- *(blazor)* Keep other fields' green through a first touch's publish ([2ae966f](https://github.com/xfunc-pty-ltd/formidable/commit/2ae966fec4df3e03f79807e57bad3209ed4f202f))

### Performance

- *(blazor)* Deliver one publish as one render batch ([14badf3](https://github.com/xfunc-pty-ltd/formidable/commit/14badf3624e6ae6a28ca85af6de53ad7dae00d07))
- *(blazor)* Render only the fields whose view changed ([feaa0cf](https://github.com/xfunc-pty-ltd/formidable/commit/feaa0cfc57d61cc5e2310743a9c8fdca632fe1b5))

## [3.0.0] - 2026-10-15

### Breaking changes

- *(blazor)* If the visitor changes a value while a submit is being checked, the submit checks again before it reports, at most three times in all. OnValidSubmit runs only after the last check has passed the values. A change made after that last check reaches OnValidSubmit unchecked. If the visitor edits during all three checks, the submit shows the last check's errors. If that check found no errors, the submit is blocked with no message, and OnValidSubmit does not run. Most apps need no change. With NormalizeOnSubmit, Normalize() can run up to three times in one submit, so it must be safe to run more than once. A test that holds a submit's check open and then changes a value sees the validator called again. The test must let those new calls finish too. ([1fb977c](https://github.com/xfunc-pty-ltd/formidable/commit/1fb977c060501051f1b4cfc24f5b2880856e1895))
- *(blazor)* ToFieldIdentifier returns (list, "0") for an element of a list that implements only IList<T> or IReadOnlyList<T>, such as ImmutableArray<T>.Builder or a JsonArray, as it already did for an array or a List<T>. It returned (list, "[0]"), so a row bound with () => Model.Tags[i] showed none of its messages and could wear the valid class. Code that looks up such a row's state or issues by (list, "[0]") passes (list, "0"), or FieldIdentifier.Create(() => Model.Tags[0]). ([f8e4160](https://github.com/xfunc-pty-ltd/formidable/commit/f8e416023af44177da46e342fb6268afb9d9e058))
- *(core)* A profile that leaves out the default rules and selects no rule of a plain AbstractValidator<T> whose class overrides neither Validate nor ValidateAsync throws InvalidOperationException wherever it is validated. A ProfiledValidator<T> already throws the same way for a ruleset name it never registered. Such a profile used to accept every value and write one Trace line. As a form's SubmitProfile, the profile shows ValidationFaultMessage from the whole-form re-check after the first render and from each live check that runs it. A submit or DiscloseLoadedValuesAsync throws the exception to its caller. As a LiveProfile alone, the profile shows the message from each live check. Validate<TModel>() lets the exception reach the host. An Include built by a factory counts as selecting, since what it builds can depend on the model. Check the profile's ruleset names against the validator's RuleSet calls, or include the default rules. ([3242e9e](https://github.com/xfunc-pty-ltd/formidable/commit/3242e9e275996fff9cbb668c3b21637519306f89))
- *(blazor)* FormidableFieldContext gains Edit(Func<ValueTask>) and TryEdit(Func<ValueTask<bool>>); OverloadResolutionPriority on the Task overloads keeps async lambdas on them. A project compiled with LangVersion 12 or lower gets CS0121 on async-lambda Edit and TryEdit calls. Use C# 13 or later, or declare the lambda's return type, as in Edit(async Task () => ...), which builds from LangVersion 10. Edit(() => repo.MoveAsync()) binds the new overload and returns a Task, so leaving it unawaited inside an async method raises CS4014. In markup that call rebinds without a warning: the click waits for the edit, and an exception from it reaches Blazor's error handling. ([165ccd4](https://github.com/xfunc-pty-ltd/formidable/commit/165ccd4742a75c570fbe5dc8b430caf0abe518a3))
- *(blazor)* With LiveDisclosure set to LiveIssueDisclosure.EngagedAndVisible, a message that DisclosureOverride shows stays when its field leaves the page (in a collapsed section, say), as long as the message still belongs to that field. In 2.0.0 the message disappeared with the field. If your override was written to show messages for fields that are off the page, you need no change. If it was meant only to show messages while their field is on the page, answer null, not false, once your page has hidden that field (a collapsed section, say). The form asks again whenever fields appear or leave, and drops the message then. A list row that is off the page can still lose its message after rows above it are added, removed or moved. It loses it if an input for any field then appears on the page or leaves it before the form checks again. Put KeepRegistered on the row's inputs to keep the message in that case. ([3a15c03](https://github.com/xfunc-pty-ltd/formidable/commit/3a15c03250efb276bc97281daf6e83334fc07cb0))
- *(blazor)* When a rule throws or times out (an HttpClient timeout, say) during a submit or a load, the form reports the failure instead of throwing it to your code. The submit is blocked, as an invalid one is. The form shows ValidationFaultMessage and raises ValidationFaulted. It also logs a warning and puts the exception in SubmitOutcome.Fault. A load shows the same message. If a newer submit or load begins its check while an older one is still checking, the older one shows no message. An older submit's Fault stays empty. A timeout while the visitor types also shows the message, where 2.0.0 showed nothing. In 2.0.0 an exception a rule threw reached your code. When the visitor pressed a Submit button inside FormidableForm, Blazor's error handling received it instead. If you caught that exception around SubmitAsync or ValidateForSubmitAsync, read SubmitOutcome.Fault instead. Around DiscloseLoadedValuesAsync, handle ValidationFaulted instead. To show your own message on the field when a service fails, catch the failure inside the rule and fail the rule with that message. Errors in Formidable's own setup, such as a profile that selects no rule, still throw from a submit or a load. ([0f4f3b4](https://github.com/xfunc-pty-ltd/formidable/commit/0f4f3b49524e042693dcd3651c083c73b336eded))

### Added

- *(blazor)* Drop a server reply the visitor has edited past ([2cef034](https://github.com/xfunc-pty-ltd/formidable/commit/2cef034824270c806c4e0bdcb3b0d0b485ef62e5))
- *(blazor)* Say when a submit is running ([9e9d3c0](https://github.com/xfunc-pty-ltd/formidable/commit/9e9d3c026dde93449994f25d189d97736d1eb712))

### Fixed

- *(blazor)* Send a throwing handler's error to the form's boundary ([8641b29](https://github.com/xfunc-pty-ltd/formidable/commit/8641b2962a325bca70e6a484f739b869bba9e81f))
- *(blazor)* Keep IsFormValid unchanged once tracking is turned off ([24df250](https://github.com/xfunc-pty-ltd/formidable/commit/24df2500193285d1865f939ff47132d5c44def85))
- *(blazor)* Rerun the checks a cancelled submit or load displaced ([b6efe4b](https://github.com/xfunc-pty-ltd/formidable/commit/b6efe4bd90d73ea44cc626766df5740fdb8adb46))
- *(blazor)* Check an edit made while a submit ran once the submit ends ([5bafe21](https://github.com/xfunc-pty-ltd/formidable/commit/5bafe21b0d4b94038ba273e70f990f040ff8cc09))
- *(blazor)* Keep a field's checking state until its own answer arrives ([82f370f](https://github.com/xfunc-pty-ltd/formidable/commit/82f370fdcd3306f372030e55c2564bd6b8fa6110))
- *(blazor)* Run an async rule once when two checks fall due together ([5a9a014](https://github.com/xfunc-pty-ltd/formidable/commit/5a9a0144c46e89b1ca01b3e51a8afaec9a05002c))
- *(blazor)* Ignore a hidden unregistered field's live error at the gate ([6405c90](https://github.com/xfunc-pty-ltd/formidable/commit/6405c90aeee3d24d83284e4becb14793763d355c))
- *(blazor)* Show the form's message if a reply names only hidden fields ([1fb934a](https://github.com/xfunc-pty-ltd/formidable/commit/1fb934a0228dd28d7bc98e9fa92d2d807adb7d02))
- *(blazor)* Focus the form when the gate stands for hidden fields ([f725733](https://github.com/xfunc-pty-ltd/formidable/commit/f725733deacff09f6996c658a1aee3bd091a51fe))
- *(blazor)* Hold back a client answer older than the latest edit ([f681b17](https://github.com/xfunc-pty-ltd/formidable/commit/f681b173e30248a5910c5244058c126ebe73a9e7))
- *(core)* Stop a PreValidate failure showing once per rule group ([478e89f](https://github.com/xfunc-pty-ltd/formidable/commit/478e89f2db867c2c7076fb3fa8764e506172cd51))
- *(core)* Let a plugin's validator types unload ([ddad3f7](https://github.com/xfunc-pty-ltd/formidable/commit/ddad3f75e89c26acb93cff1009e9d6d51475f0aa))
- *(aspnetcore)* Let a plugin's model types unload ([89a3e57](https://github.com/xfunc-pty-ltd/formidable/commit/89a3e57afe93355527d89de815630299ebce1a24))
- *(blazor)* Let a plugin's model types unload ([9863c26](https://github.com/xfunc-pty-ltd/formidable/commit/9863c2698b9aa65d2fd928f7b2a8f39d168b8700))
- *(blazor)* Keep focus where the visitor moves it during a fallback ([2fc8bbd](https://github.com/xfunc-pty-ltd/formidable/commit/2fc8bbd922b17d31cd1dcfddba96bfe43399bd8e))
- *(blazor)* Raise ValidationFaulted on the renderer's dispatcher ([940289c](https://github.com/xfunc-pty-ltd/formidable/commit/940289c186b1294d0e7b57dbae578a64673f6ea4))
- *(core)* Validate a validator that overrides ValidateAsync whole ([50c45fd](https://github.com/xfunc-pty-ltd/formidable/commit/50c45fd0d53e58bac41eda120664889edc4e88a9))

### Documentation

- Name xfunc in the README and link its Formidable page ([3a1e0c8](https://github.com/xfunc-pty-ltd/formidable/commit/3a1e0c8fe178b09a48f0c7cadd518fa97fe4d681))
- Say Formidable runs a real client's forms, without the count ([69bfd5d](https://github.com/xfunc-pty-ltd/formidable/commit/69bfd5dd27ed29a409ca893e4a6dd197bf653749))
- Say what replaces a reply and when focus can follow its apply ([5b5b7cd](https://github.com/xfunc-pty-ltd/formidable/commit/5b5b7cdfc61108f914d8971517d7681b4da1f6db))
- *(sample)* Show the disclosure form's message for a field it lacks ([733716b](https://github.com/xfunc-pty-ltd/formidable/commit/733716b218e42c3b61291163197f203918eb10cd))
- Answer by-id row binding and settle nested-rule re-runs ([d511564](https://github.com/xfunc-pty-ltd/formidable/commit/d5115643835c840c6c933a24bd167b7203e31d94))
- *(sample)* Mark each send so a stale reply is dropped ([4633f12](https://github.com/xfunc-pty-ltd/formidable/commit/4633f121b39268fa8b0b371a32c6485ea1a286bd))
- *(sample)* Lock the async page's Submit button while it submits ([5e34cd4](https://github.com/xfunc-pty-ltd/formidable/commit/5e34cd47d9c4bd0f6ea2694af4c42ee5f11570be))
- Correct where warnings show and the pass-kind heading ([f3c1db2](https://github.com/xfunc-pty-ltd/formidable/commit/f3c1db2563c7114896f96dfc52698a8a6d88ef0e))
- Explain the stale message an async setter can leave ([c41f725](https://github.com/xfunc-pty-ltd/formidable/commit/c41f72523845204bfec1c7e2eb6c2057fd66080f))
- *(sample)* Name each severity in the summaries ([6c70d96](https://github.com/xfunc-pty-ltd/formidable/commit/6c70d965992e42c8eeedbe9b21bdc0c4ad880ed9))
- Redeploy the live demo as part of each release ([949e79f](https://github.com/xfunc-pty-ltd/formidable/commit/949e79ffbb9eca15efdc4e349e241c6f055a87e5))
- Say where "checking" shows during a load and what it engages ([d275512](https://github.com/xfunc-pty-ltd/formidable/commit/d27551274dd1b30d74ec77af975548b840d8e0fc))
- Say what still updates a submit's messages with the re-check off ([b30a7c3](https://github.com/xfunc-pty-ltd/formidable/commit/b30a7c3db3a14ab6afb6be0a29418a96549b38e6))
- Say a handler throwing on every call gets past a boundary ([e91bfee](https://github.com/xfunc-pty-ltd/formidable/commit/e91bfeeabbc4de3ca35c28864164de905f4ccb93))
- Give InlineMessageLive's measured trade instead of advice ([0fd3890](https://github.com/xfunc-pty-ltd/formidable/commit/0fd3890eb0095c8b29bdb25c90606ac178afc777))
- Give the release body's shape and state the README check plainly ([32e1efa](https://github.com/xfunc-pty-ltd/formidable/commit/32e1efa105b57a68c9cc6f10e284e1b977b6e206))
- *(sample)* Correct two notes on loads and InlineMessageLive ([79fc814](https://github.com/xfunc-pty-ltd/formidable/commit/79fc814366564e74f488433f3d17c65bd7ad20dd))
- Name the form's hidden-field message the defensive gate ([3793d3d](https://github.com/xfunc-pty-ltd/formidable/commit/3793d3dc2b407bd9b22b27f7c9cfdac2dc3dfe31))
- Put a colon after each feature label in the READMEs ([34e18da](https://github.com/xfunc-pty-ltd/formidable/commit/34e18da0ca8bf06536e1ef9b57fb893d0aa9c977))
- Define FocusFallback and the model-level field at first use ([05d41d1](https://github.com/xfunc-pty-ltd/formidable/commit/05d41d1035879d6e5783bf66ca67e817dd830c80))

## [2.0.0] - 2026-10-10

### Breaking changes

- *(core)* Rules nested in a child validator written for a base type, and the rows of RuleFor(x => x.Items).ForEach(...), are read for the required mark. Such fields gain the mark and aria-required where FluentValidation requires them, and a row-filtered presence rule there answers ConditionallyRequired. GetDeclaredFieldPaths lists Items[].Sku for those rows, where it listed Items.Sku for an IEnumerable<T> property and nothing for a list or an array. Code that matches declared paths should look for Items[].Sku, and a RequiredOverride added only to supply the missing mark can be removed. ([5507a90](https://github.com/xfunc-pty-ltd/formidable/commit/5507a909a51a2a82730d87a2b9b79717091dd9f8))
- *(core)* A per-row rule such as RuleForEach(x => x.Tags).NotEmpty() leaves the list's own component unmarked, and a load leaves that component unconfirmed. GetDeclaredFieldPaths lists Tags[] instead of Tags, and GetFieldRequirement answers for Tags[0], not for Tags. Code that read the rule's requirement or declared path on the list itself reads it on the rows. ([d15805b](https://github.com/xfunc-pty-ltd/formidable/commit/d15805b41baaa142846ebee86c38abb78bb5a4de))
- *(blazor)* ToFieldIdentifier returns (list, "0") for a list or array element, the identity Blazor gives a row bound with () => Model.Tags[i]. It returned (list, "[0]"). Code that looks up such a row's state or issues by (list, "[0]") passes (list, "0"), or FieldIdentifier.Create(() => Model.Tags[0]). ([e979dfa](https://github.com/xfunc-pty-ltd/formidable/commit/e979dfa77a2a423ea90be732c8ada5c41ea613a6))
- *(core)* A NotEmpty() or NotNull() rule that fails as a warning or info draws no required mark or aria-required, and GetFieldRequirement answers NotRequired for it, where 1.x graded it as required. A presence rule whose severity is decided from the model, such as WithSeverity(x => ...), reads as ConditionallyRequired and draws no mark. With ValidatorOptions.Global.Severity set to Warning or Info, a presence rule without WithSeverity follows it and draws no mark. To keep the mark on such a field, write the rule with WithSeverity(Severity.Error) or declare the field through RequiredOverride. ([4af751e](https://github.com/xfunc-pty-ltd/formidable/commit/4af751e1f38e89b2c3d05983ffd720240e540069))
- *(aspnetcore)* A project that runs the AOT analyser gets IL3050 at each use of [Validate] (class, action or new ValidateAttribute()), worded "Using member 'Formidable.AspNetCore.ValidateAttribute.ValidateAttribute()' which has 'RequiresDynamicCodeAttribute' can break functionality when AOT compiling" and the reason. [Validate(typeof(Order), ...)] names ValidateAttribute.ValidateAttribute(params Type[]) instead. Under TreatWarningsAsErrors each is an error. EnableAotAnalyzer, PublishAot and IsAotCompatible turn the analyser on; without them, nothing changes. To keep [Validate] in an app that never publishes with Native AOT, suppress the analyser at those sites with #pragma warning disable IL3050. The pragma does not quiet the native compiler's IL3050 at a reachable new ValidateAttribute(). To publish with Native AOT, use Validate<TModel>() on minimal APIs. ([dfa3492](https://github.com/xfunc-pty-ltd/formidable/commit/dfa3492c2edff1a5f89a751be14a9ac52e21d373))

### Added

- *(blazor)* Say once why IsFormValid is untracked ([641e6d7](https://github.com/xfunc-pty-ltd/formidable/commit/641e6d7d7bb82505a401e2721f40277c0967cc90))
- *(core)* Trace a profile that selects no rule of a validator ([ec46d3d](https://github.com/xfunc-pty-ltd/formidable/commit/ec46d3d7669394f762ff922c23ff44534d486fc9))
- *(core)* Mark the core package AOT-compatible ([5ec000a](https://github.com/xfunc-pty-ltd/formidable/commit/5ec000a2c107b3daeee57b4070835a0f4c7b34d7))
- *(blazor)* Add and remove collection rows in one call ([6403937](https://github.com/xfunc-pty-ltd/formidable/commit/6403937ed83289a853b49c8137cc1a40fe028117))
- *(blazor)* Run a field's edit and report it with Edit ([ff15277](https://github.com/xfunc-pty-ltd/formidable/commit/ff15277edd353ac87d2c8099117ceacb8e7eb16d))
- *(blazor)* Name every visible issue for templates to read ([27f22b3](https://github.com/xfunc-pty-ltd/formidable/commit/27f22b36c0324f2d99cc818ce5d79436f09af603))
- *(blazor)* Template each item of the inline message lists ([bd00ca4](https://github.com/xfunc-pty-ltd/formidable/commit/bd00ca46584ef0f35614571de2d28bdf5ac432e7))
- *(blazor)* Splat attributes onto the required marker ([3a20325](https://github.com/xfunc-pty-ltd/formidable/commit/3a2032568cee58a45b1e3713bcac47da0b1366de))
- *(blazor)* Wait for the first submit with a WaitForSubmit parameter ([cb4b4c3](https://github.com/xfunc-pty-ltd/formidable/commit/cb4b4c374d0dfe9f2194deea1102c4e5ea99a98f))
- *(sample)* Fit MudBlazor inputs through FormidableField ([4283920](https://github.com/xfunc-pty-ltd/formidable/commit/42839209063f54d06739c9c75587701417a8b482))

### Fixed

- *(blazor)* Check validity after a change when the window never closes ([5aa344d](https://github.com/xfunc-pty-ltd/formidable/commit/5aa344d55f7feb5e38ed6960614153cee9b17b3d))
- *(blazor)* Warn at form build about a debounce the timer cannot arm ([cdff8d1](https://github.com/xfunc-pty-ltd/formidable/commit/cdff8d1769d72d2967c42e0a54fce5056cf11537))
- *(core)* Report a Must overlap only when its message repeats ([840e4cb](https://github.com/xfunc-pty-ltd/formidable/commit/840e4cb685edad089969b2aa2d0279e824a6cbe8))
- *(blazor)* Load enum and struct values under Native AOT ([d38b040](https://github.com/xfunc-pty-ltd/formidable/commit/d38b040c7a729e52ac574fb65a9f428eecd3331b))
- *(blazor)* Name an issue by its path when its display name is empty ([8e9224f](https://github.com/xfunc-pty-ltd/formidable/commit/8e9224fd61d14f2b825544d256f4f7a578715910))
- *(blazor)* Key summary entries and message items on their issue ([44d4fb4](https://github.com/xfunc-pty-ltd/formidable/commit/44d4fb459eb3e8c2c5a22a268cbf77cbfbb6c6d1))
- *(blazor)* Reconcile the form when a nested render changes its fields ([1e62dc6](https://github.com/xfunc-pty-ltd/formidable/commit/1e62dc64b977f54bead6dd9e7cf1f85381731588))
- Name a nullable type by the type it holds in diagnostics ([1fd2b7f](https://github.com/xfunc-pty-ltd/formidable/commit/1fd2b7faa4c799f6225dfd7c4a31b9bac035d9a7))
- *(blazor)* Retry a field-set reconcile whose handler threw ([4b1a96c](https://github.com/xfunc-pty-ltd/formidable/commit/4b1a96cf2d0c530cc490214e0db520f0aa3241b7))
- *(blazor)* Read a debounce the timer cannot take as never or zero ([1cdff06](https://github.com/xfunc-pty-ltd/formidable/commit/1cdff061af9b27e98ca0716160abcd90da494400))
- *(blazor)* Stop a zero debounce spinning while a check is out ([2040292](https://github.com/xfunc-pty-ltd/formidable/commit/20402921b7cbbb3edb0d2e1ea70044031a412d8e))
- *(blazor)* Keep IsFormValid on the latest edit after a load or submit ([5b25583](https://github.com/xfunc-pty-ltd/formidable/commit/5b25583e2fcb52a4396c79426d6b2de6e56061fe))
- *(blazor)* Honour a cancelled token before a check's answer lands ([12b3d23](https://github.com/xfunc-pty-ltd/formidable/commit/12b3d2394531aa198038bf7931babbe211cee2bf))
- *(blazor)* Ignore calls on a disposed form or validator ([9d919c6](https://github.com/xfunc-pty-ltd/formidable/commit/9d919c6d4bbe56c7e7acc934e2a3e4b363282ab0))
- *(blazor)* Skip a load's live check once its engine is disposed ([8b798c1](https://github.com/xfunc-pty-ltd/formidable/commit/8b798c18c3250baa241befb8584a32bdbd0ea4ca))
- *(blazor)* Name the loop key when index-bound rows diverge ([35dc908](https://github.com/xfunc-pty-ltd/formidable/commit/35dc908128aa511bc0983a03235a07176c1f553d))
- *(core)* End the rule walk at a factory that builds its own type ([70cf391](https://github.com/xfunc-pty-ltd/formidable/commit/70cf391a7a7dc3f6335149284ad1236fe4cfdb1b))
- *(blazor)* Never mark a dictionary entry as passing submit ([b5bc50b](https://github.com/xfunc-pty-ltd/formidable/commit/b5bc50b98bf8a3c0662313a4fe2add6906428d6c))
- *(blazor)* Show the form's message when each shown error is off screen ([87d8532](https://github.com/xfunc-pty-ltd/formidable/commit/87d85320872cf95be1de002bf61fcd87c5793972))
- *(blazor)* Send a posted callback's throw to the error boundary ([ea0843d](https://github.com/xfunc-pty-ltd/formidable/commit/ea0843d00fdc6d90b9ee448f2eb8b475fc8ae59a))

### Documentation

- State the 1.x security support posture ([b673d47](https://github.com/xfunc-pty-ltd/formidable/commit/b673d47f1627e6159088e8b02515571678dd304d))
- State the security support policy without a major number ([6dba46a](https://github.com/xfunc-pty-ltd/formidable/commit/6dba46ad545fdeb5396c34128c11d6374de4a82e))
- Check row keys while the tutorial runs in Development ([014def2](https://github.com/xfunc-pty-ltd/formidable/commit/014def21ea70be796a3995727011e2524e1dd369))
- Answer the debounce, draft-save and server re-check questions ([40f5ea1](https://github.com/xfunc-pty-ltd/formidable/commit/40f5ea1b16a812c5564a6f8b990fa6993b31da04))
- Keep a focused field clear of a sticky header ([a3d48aa](https://github.com/xfunc-pty-ltd/formidable/commit/a3d48aa6d32c9f547933b6d654b0b2a8e3d981e7))
- Troubleshoot a FluentValidation validator passed to Validator ([d3f3823](https://github.com/xfunc-pty-ltd/formidable/commit/d3f382334ccb1c9dad8d3125f4987ce8a4689dfc))
- Label the sample page under each option that has one ([0983567](https://github.com/xfunc-pty-ltd/formidable/commit/0983567db97afdc80efe1b31874bfcee32cc4028))
- Retitle stage 3's tier section and drop a one-off noun ([a199c49](https://github.com/xfunc-pty-ltd/formidable/commit/a199c49988acfe63e7b8dced046676669e89d1dd))
- Say a draft save gated on the error count refuses a warning ([aac0dc2](https://github.com/xfunc-pty-ltd/formidable/commit/aac0dc2786b8ef7774c447995205968ffe13a71d))
- *(sample)* Spell out the checklist's padded whitespace values ([f31536f](https://github.com/xfunc-pty-ltd/formidable/commit/f31536f3bae40a130a349cd9af69c014e4053fbe))
- *(sample)* Tidy three teaching bullets and name the fade coupling ([4115a9f](https://github.com/xfunc-pty-ltd/formidable/commit/4115a9fd461ae519225e0eaa51c7514ba6c75629))
- Quote the three recording test doubles in testing ([b7800eb](https://github.com/xfunc-pty-ltd/formidable/commit/b7800ebf4d91be8821197f65f4ebe54ee73921c0))
- Give the summary's unresolved order one name ([098fb45](https://github.com/xfunc-pty-ltd/formidable/commit/098fb45bbf05039ba7420fe010d980122c917426))
- Say a dictionary entry draws no required mark ([a514e0f](https://github.com/xfunc-pty-ltd/formidable/commit/a514e0f93b77b187ccd5589381a0dd9325022778))
- Say which server issues the on-page check still judges ([6034c3d](https://github.com/xfunc-pty-ltd/formidable/commit/6034c3d63ecf43d42833791d95c30dae22828963))
- Recipe for a list that needs at least N items ([561ae6c](https://github.com/xfunc-pty-ltd/formidable/commit/561ae6c05aac706bf2099bb1123446d190ea65c9))
- Name every CI job and correct the between-tags version ([6d6c262](https://github.com/xfunc-pty-ltd/formidable/commit/6d6c26296e4037c1b34dd1f97fcfb812126ecd56))
- Name the LiveDebounce window that never closes ([3dc0de6](https://github.com/xfunc-pty-ltd/formidable/commit/3dc0de601baf06bb7a329f1039e7942cc4062ccb))
- State the trimming and AOT posture of each package ([5ec04f3](https://github.com/xfunc-pty-ltd/formidable/commit/5ec04f3716ee8d9e9c994ada153d888360ed9958))
- *(sample)* Add and remove /workout attendees through the context ([e2b8d9d](https://github.com/xfunc-pty-ltd/formidable/commit/e2b8d9d9f0da8571755a60a1f43e1cba6dcf4379))
- Scope the custom-summary recipe's name fallback to text ([6251984](https://github.com/xfunc-pty-ltd/formidable/commit/6251984944d51c254b7f81306495140a828722cf))
- Name an entry by its path only where the path has text ([44629b8](https://github.com/xfunc-pty-ltd/formidable/commit/44629b8029fb0347106094a441eff4264d001025))
- *(sample)* Name FluentValidation's own name in the entry name rule ([905151c](https://github.com/xfunc-pty-ltd/formidable/commit/905151cb1bdd51def83d18afc3b5b8b02705d635))
- *(core)* Say where an issue's display name comes from ([1899223](https://github.com/xfunc-pty-ltd/formidable/commit/1899223e5baa6237463571697493bb31266c93f8))
- Scope the row-object promise to rows that are objects ([9c3f0cc](https://github.com/xfunc-pty-ltd/formidable/commit/9c3f0cc8466dd998c5144f5b39883490134bcd34))
- Add a reference page for the engine and its results ([154bdd2](https://github.com/xfunc-pty-ltd/formidable/commit/154bdd2e5c6878d380f6fadde712887c762183ce))
- *(sample)* Place the required mark on every sample page ([a4747cc](https://github.com/xfunc-pty-ltd/formidable/commit/a4747cc450ce742b1392048dc109b044d643fc8f))
- *(sample)* Render aria-required on the vanilla page's native input ([7a03bf5](https://github.com/xfunc-pty-ltd/formidable/commit/7a03bf508c81fa465e9b9b6d86dc308ea77c242a))
- *(sample)* Lead the profile and disclosure pages with steps and rules ([a8761af](https://github.com/xfunc-pty-ltd/formidable/commit/a8761af8e71be3ab937c6081c6c5004e3aef959d))
- *(sample)* Lead the field and collection pages with steps and rules ([aa29fb4](https://github.com/xfunc-pty-ltd/formidable/commit/aa29fb40732540b46eb87ad7341edb225a5b34b8))
- *(sample)* Lead the submit and summary pages with steps and rules ([d55bf1d](https://github.com/xfunc-pty-ltd/formidable/commit/d55bf1da566c478f804631e70dda04a1ed422658))
- *(sample)* Lead the UI and model pages with steps and rules ([f5fba90](https://github.com/xfunc-pty-ltd/formidable/commit/f5fba9000dbadc6f4fcdc30f5e74a6ce06ea5d92))
- *(sample)* Turn the full workout page into a guided tour ([cd0835e](https://github.com/xfunc-pty-ltd/formidable/commit/cd0835e2c6a5a9dd722ada8e1a9224eb4fdb6bc8))
- *(sample)* Set the disclosure page's second form apart ([3a10ef1](https://github.com/xfunc-pty-ltd/formidable/commit/3a10ef1f6c311992296835d6276d81a60f44de9d))
- *(sample)* Follow each page's steps in the release checklist ([9175b6a](https://github.com/xfunc-pty-ltd/formidable/commit/9175b6accf1fa9bde24bcf9369be2504158f68b6))
- Say Enter sends nothing on the server sample ([310a259](https://github.com/xfunc-pty-ltd/formidable/commit/310a25952c07731b3bc0edc8357a00083a4ff612))
- Say what the server sample shows before a submit in two recipes ([6781939](https://github.com/xfunc-pty-ltd/formidable/commit/6781939fac0d12ef36bbdf68dcbb4798b88d8111))
- Give the server sample's options entry both of its conditions ([b3d8773](https://github.com/xfunc-pty-ltd/formidable/commit/b3d87735edda4ac6ad61eb668807fd4582034c92))
- Say which rule moves take the required mark with them ([56b7b73](https://github.com/xfunc-pty-ltd/formidable/commit/56b7b73e4c198b985e0964ed3c823195ea138a28))
- List the browser tests that span pages ([04620bf](https://github.com/xfunc-pty-ltd/formidable/commit/04620bf3a04c60b02d8eb0e7a7ea012bfe09247d))
- Key a loop of index-bound rows by the list it renders ([373de96](https://github.com/xfunc-pty-ltd/formidable/commit/373de967c67bdaf49c00a938856e4df6dcef8def))
- Say a waiting field keeps a loaded message back once it renders ([49b3077](https://github.com/xfunc-pty-ltd/formidable/commit/49b30775ea61aae2519602941cdc8a894d812259))
- Say which fields the re-check answers after a blocked submit ([5b78148](https://github.com/xfunc-pty-ltd/formidable/commit/5b78148825b20d75392ecb234add3b0fc9bee345))
- *(blazor)* Say GetIssues can list one message twice ([4880fcd](https://github.com/xfunc-pty-ltd/formidable/commit/4880fcdba65662f6dd1ccd8df2ec59f3744ec158))
- Give the summary recipe's class its namespace ([7c876a3](https://github.com/xfunc-pty-ltd/formidable/commit/7c876a38d1bce6e1af2e93f030ec1324a8ae7427))
- Say what the kit page's unset template renders ([093dd2a](https://github.com/xfunc-pty-ltd/formidable/commit/093dd2af45224a3aa3b6a0b5b5f3691594fc0b2e))
- *(sample)* Drop process notes from the checklist and the project file ([28001be](https://github.com/xfunc-pty-ltd/formidable/commit/28001bec56d1c94bbe39cfb1edb5440f30a1229d))
- Say a server reply also puts its fields under watch ([3967ef9](https://github.com/xfunc-pty-ltd/formidable/commit/3967ef9739b4cb3b920f23ddcf37234696aabdc9))
- Turn six sample-line em dashes into colons on the options page ([25c5904](https://github.com/xfunc-pty-ltd/formidable/commit/25c590431f7ca4d93bfc85d416104b4c48d19922))
- *(blazor)* Say which fields off the page still show a submit error ([de7a874](https://github.com/xfunc-pty-ltd/formidable/commit/de7a874261d1c7f6a2f5cf1921c24431d69307f0))
- Scope the dictionary green claim to an input bound to the entry ([4a9494e](https://github.com/xfunc-pty-ltd/formidable/commit/4a9494e68df3d9b2b01a4493ac0f91a263761592))
- Say where a missing body never reaches the filter ([3ab1082](https://github.com/xfunc-pty-ltd/formidable/commit/3ab108220e88ffcaf946bb967db7cf3c833a9f54))
- Mark the tutorial's required fields from stage 2 on ([0b20ff4](https://github.com/xfunc-pty-ltd/formidable/commit/0b20ff4c624b6c73254be584f5ab8dd562937e8c))
- Require the tutorial's members with NotEmpty() ([5c5a9c1](https://github.com/xfunc-pty-ltd/formidable/commit/5c5a9c1a642daed043d1449ea1ac2d17896ad058))
- Say what the tutorial's row-key check catches ([bb51d2d](https://github.com/xfunc-pty-ltd/formidable/commit/bb51d2ded8bc719321c72db07284576baf9b58aa))
- *(sample)* Split the tutorial server's message at its full stop ([60d8a18](https://github.com/xfunc-pty-ltd/formidable/commit/60d8a184e815f5c2c38dc64ad496c2c133d28604))
- *(sample)* Cover the tutorial's stages in the release checklist ([a06870b](https://github.com/xfunc-pty-ltd/formidable/commit/a06870be6c56b1172d31b1a4e96ba422d38a09e6))
- *(sample)* Shorten the workout page's dietary notes message ([494d5af](https://github.com/xfunc-pty-ltd/formidable/commit/494d5af044c82c09a72df688640a1c92a88962d5))
- *(sample)* Label the custom profiles box Read time (minutes) ([915ecdb](https://github.com/xfunc-pty-ltd/formidable/commit/915ecdb6c97000079285a8af14c1f6b04000a15d))
- Adopt the Contributor Covenant as the code of conduct ([421d0f2](https://github.com/xfunc-pty-ltd/formidable/commit/421d0f25b337c1d5bad26608493a52f573c444f3))
- Say warnings and infos never block a submit ([dd9c76b](https://github.com/xfunc-pty-ltd/formidable/commit/dd9c76b8e9b63e1bc22ddbacc076ccd4a45612fd))
- Retake the tutorial screenshots for stages 2 to 6 ([9092d5e](https://github.com/xfunc-pty-ltd/formidable/commit/9092d5e20d4b391d4c60b47b9711f8a83b1dd5e9))
- Retake the hero images and the social preview ([ed32e4b](https://github.com/xfunc-pty-ltd/formidable/commit/ed32e4b5dbec8b41ae01cae53e3f74705c8c9bf0))
- Describe what the README's hero image shows ([68d1936](https://github.com/xfunc-pty-ltd/formidable/commit/68d193687a9bb3f9af3b4fa41fb5ad3387203bd1))
- Fire bUnit events through InvokeAsync in the testing guide ([4c349bc](https://github.com/xfunc-pty-ltd/formidable/commit/4c349bc08ecd5213fa8c6d5d2283598f59dd517e))

## [1.0.2] - 2026-09-27

### Fixed

- *(blazor)* Let a re-check set IsValidating on fields in LiveDebounce ([36c173a](https://github.com/xfunc-pty-ltd/formidable/commit/36c173ab1a0873c69bdbc773fc7d750f4874893f), [#19](https://github.com/xfunc-pty-ltd/formidable/issues/19))
- *(blazor)* List a mid-submit server reply in VisibleErrorSummary ([47a9ea9](https://github.com/xfunc-pty-ltd/formidable/commit/47a9ea988e15abe4bd811095bc1cf313592a6da8), [#20](https://github.com/xfunc-pty-ltd/formidable/issues/20))

### Documentation

- Bring the release runbook up to the 1.x release shape ([f88e8ff](https://github.com/xfunc-pty-ltd/formidable/commit/f88e8ff2379c7b64e2be2429100d5c85fa277724))
- Split the XML docs paragraph in CONTRIBUTING ([314aa7e](https://github.com/xfunc-pty-ltd/formidable/commit/314aa7e2dc9cc0c8a8bcaabb299de7529fe0431f))

## [1.0.1] - 2026-09-24

### Fixed

- *(blazor)* Keep a server reply until something newer answers ([94f6db4](https://github.com/xfunc-pty-ltd/formidable/commit/94f6db4f56fdab6b2d066e9f0a93f51663619d31), [#18](https://github.com/xfunc-pty-ltd/formidable/issues/18))

### Documentation

- Find a kit field by its id in component tests ([28abd5b](https://github.com/xfunc-pty-ltd/formidable/commit/28abd5b074a4aec00c43b73f63530b6e3ce11428))

## [1.0.0] - 2026-09-22

### Added

- *(core)* Profiles, the report model, and the validator seam ([d3b9e07](https://github.com/xfunc-pty-ltd/formidable/commit/d3b9e07add81ede31ea302d5f2466d209397eeae))
- *(blazor)* The validation engine and the two form roots ([5cb6bc7](https://github.com/xfunc-pty-ltd/formidable/commit/5cb6bc7225bc7505dad8ea91de75e4fe7e6b8637))
- *(blazor)* The headless component kit ([b4b7c86](https://github.com/xfunc-pty-ltd/formidable/commit/b4b7c869aadfb32743aae91474e5e542aff3c0c2))
- *(aspnetcore)* Validation filters and the shared wire contract ([83f00f8](https://github.com/xfunc-pty-ltd/formidable/commit/83f00f8b57feca993da8b1526455a10ed497d91f))
- *(sample)* The sample app, its API, and the first teaching pages ([32812e0](https://github.com/xfunc-pty-ltd/formidable/commit/32812e09da0d3090eaed3d12b8ed9d444a17c0c4))
- *(sample)* The xfunc Soft theme and the styled validation surface ([a86d1e8](https://github.com/xfunc-pty-ltd/formidable/commit/a86d1e8cbcf2a6f7812a0bc75fcc0344531cbd14))
- *(sample)* Teaching panels on every page ([a27d988](https://github.com/xfunc-pty-ltd/formidable/commit/a27d9886eb042425da6b065e0400503c5d8e763d))
- *(sample)* Field state, normalize, and five more pages ([4dba94d](https://github.com/xfunc-pty-ltd/formidable/commit/4dba94dbc26c6409a84ebd55f210d6fa3243f0cb))
- *(sample)* The event-registration workout page ([1e530e2](https://github.com/xfunc-pty-ltd/formidable/commit/1e530e20731b3c028d1d6daffefa2012b5ad88f1))
- *(blazor)* The input base opens as the extension point ([e54aea2](https://github.com/xfunc-pty-ltd/formidable/commit/e54aea27abfc9e58619a60f52f3ed45ea0a1fb75))
- *(blazor)* Own the server round trip and the first wiring mistakes ([5d864c6](https://github.com/xfunc-pty-ltd/formidable/commit/5d864c616ceab47ec17ae774d1ae5655d68ea3ee))
- *(blazor)* Typed number and date inputs on the curated seam ([822bba7](https://github.com/xfunc-pty-ltd/formidable/commit/822bba763831b5d5f271e1b2927d11757e7145bf))
- *(blazor)* LiveDebounce, validity tracking, and the diagnostics ([fd83a2f](https://github.com/xfunc-pty-ltd/formidable/commit/fd83a2fc447f9c7f2309633f97aa3efe8774b835))
- *(blazor)* Order issues by the page, focus the first error ([fe0289f](https://github.com/xfunc-pty-ltd/formidable/commit/fe0289f1b729de12d21b5ce0bcd3f6791cf3dbc9))
- *(core)* Memoize an async rule, run each rule once after a submit ([ff6bcb4](https://github.com/xfunc-pty-ltd/formidable/commit/ff6bcb4d2b3ae7f09a0f0afd82f4b45a4dc006c1))
- *(blazor)* A field's class can say warning or info, not just valid ([1296313](https://github.com/xfunc-pty-ltd/formidable/commit/1296313ff9b142f3097ba3e22c54268694d857b7))
- *(blazor)* Attach mode notices the page changing ([b62e01a](https://github.com/xfunc-pty-ltd/formidable/commit/b62e01aa4850ad2fc7d5781483383908b98e2424))
- *(blazor)* Engagement is a committed value change ([5976586](https://github.com/xfunc-pty-ltd/formidable/commit/5976586bbf3c80d586ebbf49955434cc709701a2))
- *(core)* Rule-level selection and execution on the adapter ([e9cdab5](https://github.com/xfunc-pty-ltd/formidable/commit/e9cdab5e5554178d89665653dd6c384ff9fda79b))
- *(blazor)* Derive the disclosure channels from the verdict store ([93ee620](https://github.com/xfunc-pty-ltd/formidable/commit/93ee620bcf45b40048f4f672db01827c842d7026))
- *(blazor)* The live channel defaults to the submit profile ([d0a5df9](https://github.com/xfunc-pty-ltd/formidable/commit/d0a5df9d0f140170f7ea391b3dfafa75ac1a2a1d))
- *(sample)* A success colour and one live-channel story ([2ee8e63](https://github.com/xfunc-pty-ltd/formidable/commit/2ee8e63ad8ecbd89d4ef09e33aa6173ed7462185))
- *(blazor)* Derive the required marker from the validator's rules ([9e4cda9](https://github.com/xfunc-pty-ltd/formidable/commit/9e4cda914efbcc6a48c6d9bb6b685393e7d62dd8))
- *(blazor)* Say what a form's loaded values have already earned ([da05991](https://github.com/xfunc-pty-ltd/formidable/commit/da05991f01e67e1574f1b08713bcece4b2588c0a))
- *(blazor)* Typed ChildContent and the model-level message ([da1f8f0](https://github.com/xfunc-pty-ltd/formidable/commit/da1f8f044d351b450e8a20a881211d817a751391))
- *(blazor)* A form writes the sentences the engine puts on screen ([a3445c2](https://github.com/xfunc-pty-ltd/formidable/commit/a3445c25e23430acfaacdf2449cbe5a3242f30d6))
- *(blazor)* The dialog-safe focus sequence and overflow currency ([d7d8df7](https://github.com/xfunc-pty-ltd/formidable/commit/d7d8df7b8dd3af29ece1e5f8a81a06b1a4d2561c))
- *(blazor)* Hold the valid vouch while a re-answer is on its way ([df6ab1b](https://github.com/xfunc-pty-ltd/formidable/commit/df6ab1bc3cffd9a9c88e479c9af43f7d4b7e7d17))
- *(blazor)* Resolve the engine's TimeProvider from the container ([cf4fab3](https://github.com/xfunc-pty-ltd/formidable/commit/cf4fab3070f7d6e6fd9e4e216ba53d4d2bbe47c2))
- *(sample)* The six-stage tutorial app ([491505d](https://github.com/xfunc-pty-ltd/formidable/commit/491505d5ae510e996756f2e86b8baef45dedb9f5))
- *(blazor)* The form goes inert until interactivity arrives ([d7347f5](https://github.com/xfunc-pty-ltd/formidable/commit/d7347f5aaa4f050304c531cc28ac652307ce0eaf))
- *(core)* Keep the overlap diagnostic in release builds ([d0d95cc](https://github.com/xfunc-pty-ltd/formidable/commit/d0d95cceeb16968255532cc87a3f88ec8f36713f))

### Fixed

- *(blazor)* Replace a server verdict per apply, scope the pending flag ([8a280ab](https://github.com/xfunc-pty-ltd/formidable/commit/8a280ab2d07d7a1a10867459d1f43376c97e1cb2))
- *(blazor)* Scope the post-submit re-check to the edited fields ([e674d3c](https://github.com/xfunc-pty-ltd/formidable/commit/e674d3c121044bf63e6b2d96ca4679f1e1d8a0e9))
- *(blazor)* Reconcile when the page moves the fields around ([876b597](https://github.com/xfunc-pty-ltd/formidable/commit/876b597191ab8eaa21feee57213558e8fa855eec))
- *(blazor)* Re-deliver a click the page displaced under the pointer ([d290f35](https://github.com/xfunc-pty-ltd/formidable/commit/d290f35d35efb6253f58fea0e517ebb692919e65))
- *(core)* Read scoped children as FluentValidation runs them ([b44e670](https://github.com/xfunc-pty-ltd/formidable/commit/b44e670edbaf7970d16c3d614afb357d7c470fbb))
- *(aspnetcore)* Decide strictness at build, delegate the null body ([5105111](https://github.com/xfunc-pty-ltd/formidable/commit/5105111789feddef99ed8595a45efd19eb83ae92))
- *(blazor)* Harden disposal and sanitize every diagnosed path ([8338e26](https://github.com/xfunc-pty-ltd/formidable/commit/8338e2692ad21b897e61b30e929a0beeb90edc19))
- *(aspnetcore)* Build the 400's errors without ModelState ([dd00385](https://github.com/xfunc-pty-ltd/formidable/commit/dd003859f01912fe80619a908738fa0d4fbb3eb2))
- *(sample)* Place the silent indicator, and pin what Enter does ([f164c11](https://github.com/xfunc-pty-ltd/formidable/commit/f164c11c1e0ad2e801813ae8fe4495bbb1de0f1a))
- *(sample)* Refuse a stored culture the platform does not know ([6c9c310](https://github.com/xfunc-pty-ltd/formidable/commit/6c9c31092f9401808cdb194df5c09f639b7ca9d3))
- *(core)* Make reading the wire problem trim-safe ([5ed91c2](https://github.com/xfunc-pty-ltd/formidable/commit/5ed91c29e2878901578497d2b4fb470df6999c0e))

### Performance

- Cheaper passes, bounded caches, and a trim-ready release lane ([6129599](https://github.com/xfunc-pty-ltd/formidable/commit/612959910b6f994fb5e198da1ff28a340b91124d))
- *(core)* Run a pass's stale rules in one selector-filtered call ([e2e393f](https://github.com/xfunc-pty-ltd/formidable/commit/e2e393f16a0133ae90f9bdfa1fb2cc7287daee59))
- *(blazor)* Skip the shadow map when nothing shadows ([aaad0b9](https://github.com/xfunc-pty-ltd/formidable/commit/aaad0b90d194702ff2b484ce75ea54c11b2671c5))

### Documentation

- The first documentation corpus ([12ad84e](https://github.com/xfunc-pty-ltd/formidable/commit/12ad84eadd772628b56d6bb906c8c08c34792684))
- Map behaviours to their settings in one recipes page ([48b6888](https://github.com/xfunc-pty-ltd/formidable/commit/48b688849e342c993082e750e74a5726aae147cb))
- Rewrite the learn path in the library's own voice ([54c6b9d](https://github.com/xfunc-pty-ltd/formidable/commit/54c6b9df33ba9fc678ddb21eb3d70f9e9165420d))
- Teach testing, every option, and the three-file quickstart ([1428391](https://github.com/xfunc-pty-ltd/formidable/commit/1428391dc8ba5c7a7b3c056412000919fc6fefc0))
- A truth sweep over the aria, suppression and hosting claims ([d73d64a](https://github.com/xfunc-pty-ltd/formidable/commit/d73d64aec459522270a19ee43145ee1271fe217e))
- Hold every page to the code it describes ([6f5f962](https://github.com/xfunc-pty-ltd/formidable/commit/6f5f962d7bbcd7022fdbf023d805c00e58a5cd68))
- The tutorial teaches the library stage by stage ([58f584d](https://github.com/xfunc-pty-ltd/formidable/commit/58f584d57dd85ccd8ae94e6d270db6264335d6e3))
- Recipes end at their steps and the references read scan-first ([bfef1c6](https://github.com/xfunc-pty-ltd/formidable/commit/bfef1c68364b18a5e639cc04562617df99b09385))
- Prescriptive hosting models and a plainer front door ([e89b437](https://github.com/xfunc-pty-ltd/formidable/commit/e89b4372dcb9bcdebb0296fff783f227b88ac71c))
- Answer-shaped concepts and asides in parentheses ([673b2d1](https://github.com/xfunc-pty-ltd/formidable/commit/673b2d1a776ba30879ae366b3a9423a43761bde3))
- The engine's mechanics move to one internals page ([36763c7](https://github.com/xfunc-pty-ltd/formidable/commit/36763c79faf93cad3e72bb431a141c59c077fe3e))
- Every page speaks the reader's own terms ([ef65a53](https://github.com/xfunc-pty-ltd/formidable/commit/ef65a53568251d712fc0280cd76b04a94a732ae5))
- Route a symptom from the README to its answer ([e5a4407](https://github.com/xfunc-pty-ltd/formidable/commit/e5a4407c67e2aaeefabe7ca7142dbb24df3ace1e))
- Rewrite every XML comment to the reference shape ([43fb858](https://github.com/xfunc-pty-ltd/formidable/commit/43fb8584ab5ca74129580d2260542640ffe82e17))
- True up six claims read against the code ([320f0fb](https://github.com/xfunc-pty-ltd/formidable/commit/320f0fbd259e1a8d0a4420132da42e5dd6fe0f6c))
- Hold every remark to one caveat of at most eighty words ([ffbcbcd](https://github.com/xfunc-pty-ltd/formidable/commit/ffbcbcdbe67e5a37f6d2a1bc44ab4219147cd8ba))
- The child-selection rule and how a module plan is written ([aa2fded](https://github.com/xfunc-pty-ltd/formidable/commit/aa2fded1299be41e77eadb81ec945fee86304b3e))
- Strip the publish-day markers from the packed README ([3ec565a](https://github.com/xfunc-pty-ltd/formidable/commit/3ec565a46067e3624dea19f2c1e3a979576f534b))
- Trim the packed README's hosting tail to the live docs ([f26bf59](https://github.com/xfunc-pty-ltd/formidable/commit/f26bf5924a41458863f5b767680fb0c8bdf776b2))
- Releases are the maintainer's; commits follow one shape ([e96118f](https://github.com/xfunc-pty-ltd/formidable/commit/e96118fe1813fa87a0eab3732633370065d7aca6))
- Fold the commit shape into the existing conventions section ([63d5ff6](https://github.com/xfunc-pty-ltd/formidable/commit/63d5ff62f622ea27e711f4a69902af0f1d9606b5))
- Explain the fork and pull request flow ([e3c8cb9](https://github.com/xfunc-pty-ltd/formidable/commit/e3c8cb96fde4920bc5a18796ed6973762c19d661))
- Let the packages table's dependency cells wrap ([e278362](https://github.com/xfunc-pty-ltd/formidable/commit/e2783625afaff47fba38752cf79bf1623c9e24e5))
- Break the longest dependency token across lines ([1440286](https://github.com/xfunc-pty-ltd/formidable/commit/1440286838c008d8bafb8b46e1f4e40471ca910e))
- Show a mixed verdict in the hero captures ([7b042e5](https://github.com/xfunc-pty-ltd/formidable/commit/7b042e575a5f02d1e15047106b15645d6c059ae2))
- Describe the release the way any maintainer runs it ([445c64e](https://github.com/xfunc-pty-ltd/formidable/commit/445c64ed81a94d74552b221eeb65c1248797dd1d))
- State the key's source plainly and the username's shape ([4cc0fae](https://github.com/xfunc-pty-ltd/formidable/commit/4cc0fae142bca6160239a77debd270703ca1669c))
- Trimming happens at publish, and the defaults come first-class ([bb84eb5](https://github.com/xfunc-pty-ltd/formidable/commit/bb84eb5b3c9c514fbdbdadd32dee43d27cad21b2))
- Retire the publish-day markers ([6255237](https://github.com/xfunc-pty-ltd/formidable/commit/62552376cd6712bc79a8cbe41fdae72fbcd05d11))

[3.4.0]: https://github.com/xfunc-pty-ltd/formidable/releases/tag/v3.4.0
[3.3.0]: https://github.com/xfunc-pty-ltd/formidable/releases/tag/v3.3.0
[3.2.1]: https://github.com/xfunc-pty-ltd/formidable/releases/tag/v3.2.1
[3.2.0]: https://github.com/xfunc-pty-ltd/formidable/releases/tag/v3.2.0
[3.1.0]: https://github.com/xfunc-pty-ltd/formidable/releases/tag/v3.1.0
[3.0.0]: https://github.com/xfunc-pty-ltd/formidable/releases/tag/v3.0.0
[2.0.0]: https://github.com/xfunc-pty-ltd/formidable/releases/tag/v2.0.0
[1.0.2]: https://github.com/xfunc-pty-ltd/formidable/releases/tag/v1.0.2
[1.0.1]: https://github.com/xfunc-pty-ltd/formidable/releases/tag/v1.0.1
[1.0.0]: https://github.com/xfunc-pty-ltd/formidable/releases/tag/v1.0.0
