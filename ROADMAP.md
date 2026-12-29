# Interlace roadmap

The public toolkit starts with C#, C++ and Rust. The next goal is to make it easier to bring an existing function into a module and test it in each language. More language targets and compatibility layers are planned. No release dates are set.

## First contributions

Pick a task and check [open issues](https://github.com/BeforeEuclid/Interlace-Ecosystem/issues) for work in progress. The [contributor guide](CONTRIBUTING.md) explains how to run the checks.

### Catch a parameter swap

Add two update cases to [checks/Program.cs](checks/Program.cs). Use a function with two `text` parameters, `first` and `last`. A newer version with the same order must pass. Swapping just those names must fail, even though both types still match.

[Draft an issue for parameter order](https://github.com/BeforeEuclid/Interlace-Ecosystem/issues/new?title=Add%20update%20checks%20for%20swapped%20parameters&body=In%20checks%2FProgram.cs%2C%20test%20two%20text%20parameters%20named%20first%20and%20last.%20A%20new%20version%20with%20unchanged%20order%20should%20pass.%20Swapping%20the%20names%20should%20fail.)

### Test a name reserved in just one language

Add an agreement with a parameter named `class` and bodies for C# and Rust. Show that the parser accepts the declaration, the C# emitter rejects the name, and the Rust emitter preserves it. Keep both cases in [checks/Program.cs](checks/Program.cs).

[Draft an issue for reserved names](https://github.com/BeforeEuclid/Interlace-Ecosystem/issues/new?title=Test%20a%20parameter%20name%20reserved%20in%20C%23%20but%20allowed%20in%20Rust&body=Use%20a%20public%20example%20with%20a%20parameter%20named%20class.%20In%20checks%2FProgram.cs%2C%20show%20that%20parsing%20succeeds%2C%20C%23%20emission%20fails%20and%20Rust%20emission%20preserves%20the%20name.)

### Walk through a breaking update

Write a short guide under `docs/` and link it from the README. Pack two versions of a small, original module and rename one parameter in the second. Show the failing `check` command, restore the name, and show a passing update. Try the commands in a fresh directory and use a new filename for every output.

[Draft an issue for the update guide](https://github.com/BeforeEuclid/Interlace-Ecosystem/issues/new?title=Document%20a%20breaking%20module%20update%20and%20its%20fix&body=Write%20a%20guide%20under%20docs%2F%20and%20link%20it%20from%20the%20README.%20Show%20a%20parameter%20rename%20failing%20check%20and%20the%20restored%20name%20passing.%20Test%20with%20new%20output%20paths.)
