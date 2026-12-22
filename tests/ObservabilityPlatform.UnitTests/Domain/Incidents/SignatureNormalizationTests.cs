using ObservabilityPlatform.Domain.Incidents;

namespace ObservabilityPlatform.UnitTests.Domain.Incidents;

/// <summary>Exception type and stack frame normalization (ARCHITECTURE section 7.2, D-014).</summary>
public sealed class SignatureNormalizationTests
{
    private static readonly string[] Namespaces = ["Orders", "Billing.Core", "Acme.Shop.Api", "com.example.orders"];
    private static readonly string[] Types = ["OrderService", "InvoiceJob", "Repository`1", "Cache`2", "Handler"];
    private static readonly string[] Methods = ["CreateAsync", "Run", "Get", "Handle", "Validate"];

    [Theory]
    [InlineData("System.InvalidOperationException", "System.InvalidOperationException")]
    [InlineData("  System.InvalidOperationException  ", "System.InvalidOperationException")]
    [InlineData("System.Collections.Generic.List`1", "System.Collections.Generic.List")]
    [InlineData(
        "System.Collections.Generic.List`1[[System.String, System.Private.CoreLib, Version=10.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e]]",
        "System.Collections.Generic.List")]
    [InlineData("MyApp.Errors.OrderException, MyApp, Version=1.2.3.4, Culture=neutral, PublicKeyToken=null", "MyApp.Errors.OrderException")]
    [InlineData("Foo.Bar<System.String>", "Foo.Bar")]
    [InlineData("Foo.Outer+Inner", "Foo.Outer+Inner")]
    [InlineData("Foo|Bar", "FooBar")]
    [InlineData(".Foo.", "Foo")]
    [InlineData("Foo]Bar", "FooBar")]
    [InlineData("Foo[[Bar],Baz]Qux", "FooQux")]
    [InlineData("`1", "")]
    [InlineData("java.lang.IllegalStateException", "java.lang.IllegalStateException")]
    public void ExceptionType_Normalize(string type, string expected) =>
        ExceptionTypeName.Normalize(type).ShouldBe(expected);

    [Fact]
    public void ExceptionType_Normalize_CutsToMaxLength()
    {
        ExceptionTypeName.Normalize(new string('T', 600)).Length.ShouldBe(ExceptionTypeName.MaxLength);
        Should.Throw<ArgumentNullException>(() => ExceptionTypeName.Normalize(null!));
    }

    [Theory]
    [InlineData("Npgsql.PostgresException", "PostgresException")]
    [InlineData("Error", "Error")]
    [InlineData(".Error", "Error")]
    [InlineData("Foo.Outer+Inner", "Outer+Inner")]
    public void ExceptionType_ShortName_DropsTheNamespace(string type, string expected) =>
        ExceptionTypeName.ShortName(type).ShouldBe(expected);

    [Fact]
    public void ExceptionType_ShortName_Null_Throws() =>
        Should.Throw<ArgumentNullException>(() => ExceptionTypeName.ShortName(null!));

    [Theory]
    // .NET: plain, async state machine, closures, lambdas, local functions, generics, IL offsets, constructors.
    [InlineData("   at Orders.OrderService.CreateAsync(Order order) in /src/Orders/OrderService.cs:line 42", "Orders.OrderService.CreateAsync")]
    [InlineData(@"at Orders.OrderService.<CreateAsync>d__12.MoveNext() in C:\src\Orders\OrderService.cs:line 88", "Orders.OrderService.CreateAsync")]
    [InlineData("at Orders.OrderService.<>c__DisplayClass5_0.<CreateAsync>b__0(Order o)", "Orders.OrderService.CreateAsync")]
    [InlineData("at Orders.OrderService.<>c.<CreateAsync>b__5_0(Order o)", "Orders.OrderService.CreateAsync")]
    [InlineData("at Orders.OrderService.<CreateAsync>g__Validate|5_0(Order o)", "Orders.OrderService.CreateAsync.Validate")]
    [InlineData("at Orders.OrderService.<CreateAsync>g__Validate(Order o)", "Orders.OrderService.CreateAsync.Validate")]
    [InlineData("at Orders.OrderService.<>g__Validate|0_0(Order o)", "Orders.OrderService.Validate")]
    [InlineData("at Program.<<Main>$>g__Run|0_0() in /src/Program.cs:line 9", "Program.Main.Run")]
    [InlineData("at Orders.OrderService.<>c.<<CreateAsync>b__5_0>d.MoveNext()", "Orders.OrderService.CreateAsync")]
    [InlineData("at System.Collections.Generic.Dictionary`2.FindValue(TKey key)", "System.Collections.Generic.Dictionary.FindValue")]
    [InlineData("at Orders.Repository`1.Get[TKey](TKey id)", "Orders.Repository.Get")]
    [InlineData("at Orders.OrderService.CreateAsync + 0x2a", "Orders.OrderService.CreateAsync")]
    [InlineData("at Orders.Order..ctor(Int32 id)", "Orders.Order.ctor")]
    [InlineData("at Program.<Main>$(String[] args) in /src/Program.cs:line 3", "Program.Main")]
    [InlineData("at Orders.Worker.MoveNext()", "Orders.Worker.MoveNext")]
    // Only the MoveNext of a state machine is dropped, once.
    [InlineData("at MoveNext()", "MoveNext")]
    [InlineData("at Orders.<Run>d__1.MoveNext.MoveNext()", "Orders.Run.MoveNext")]
    [InlineData("at Orders.<Run>.MoveNext()", "Orders.Run.MoveNext")]
    [InlineData("at Orders.<Run>b__0_0.MoveNext()", "Orders.Run.MoveNext")]
    [InlineData("at Orders.<Run>g__|5_0()", "Orders.Run")]
    // Generic arguments, nested ones included, wherever they are.
    [InlineData("at Orders.Get<TKey>(TKey id)", "Orders.Get")]
    [InlineData("at Orders.Repository[Dictionary[String]Int32].Find(Int32 id)", "Orders.Repository.Find")]
    // Java.
    [InlineData("at com.example.orders.OrderService.create(OrderService.java:42)", "com.example.orders.OrderService.create")]
    [InlineData("at com.example.orders.OrderService.lambda$create$0(OrderService.java:57)", "com.example.orders.OrderService.lambda$create")]
    [InlineData("at com.example.Foo$1.run(Foo.java:10)", "com.example.Foo.run")]
    // Node.js.
    [InlineData("at OrderService.create (/app/src/orders.js:42:13)", "OrderService.create")]
    [InlineData("at async OrderService.create (/app/src/orders.js:42:13)", "OrderService.create")]
    [InlineData("at new Order (/app/src/order.js:5:11)", "Order")]
    [InlineData("at Object.<anonymous> (/app/index.js:1:1)", "Object.anonymous")]
    [InlineData("at /app/src/index.js:10:5", "index.js")]
    [InlineData("at /index.js:10:5", "index.js")]
    // Reported locations.
    [InlineData("Orders.OrderService.Create", "Orders.OrderService.Create")]
    [InlineData("  OrderService.cs:42  ", "OrderService.cs")]
    [InlineData("OrderService.cs : line 42", "OrderService.cs")]
    public void NormalizeFrame_Examples(string frame, string expected) =>
        StackFrames.NormalizeFrame(frame).ShouldBe(expected);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("at 0x00007FF6A1B2C3D4")]
    [InlineData("()")]
    [InlineData("at <>c.<>b__0()")]
    public void NormalizeFrame_NothingMeaningful_IsNull(string? frame) =>
        StackFrames.NormalizeFrame(frame).ShouldBeNull();

    [Fact]
    public void NormalizeFrame_LongInput_IsCutToMaxLength()
    {
        var normalized = StackFrames.NormalizeFrame("at " + string.Join('.', Enumerable.Repeat("Segment", 200)) + "()");

        normalized!.Length.ShouldBeLessThanOrEqualTo(StackFrames.MaxLength);
        normalized.ShouldNotEndWith(".");
    }

    [Fact]
    public void NormalizeFrame_DeeplyNestedGenerics_StaysBounded()
    {
        var frame = "at " + new string('<', 2_000) + "Main" + new string('>', 2_000) + "()";

        Should.CompleteIn(() => StackFrames.NormalizeFrame(frame), TimeSpan.FromSeconds(2));
    }

    [Theory]
    [InlineData("System.InvalidOperationException: boom\n   at A.B()\n   at C.D()", "at A.B()")]
    [InlineData("System.InvalidOperationException: boom\r\n   at A.B()\r\n", "at A.B()")]
    [InlineData("Traceback (most recent call last):\n  File \"x.py\", line 1", "Traceback (most recent call last):")]
    [InlineData(null, null)]
    [InlineData(" \n ", null)]
    public void FirstFrame_IsTheFirstAtLine_OrTheFirstLine(string? stackTrace, string? expected) =>
        StackFrames.FirstFrame(stackTrace).ShouldBe(expected);

    [Fact]
    public void MainLocation_PrefersTheReportedLocation()
    {
        StackFrames.MainLocation("Orders.Api.Post", "at A.B()").ShouldBe("Orders.Api.Post");
        StackFrames.MainLocation("()", "at A.B()").ShouldBe("A.B");
        StackFrames.MainLocation(null, "at A.B()").ShouldBe("A.B");
        StackFrames.MainLocation(null, null).ShouldBeNull();
    }

    [Fact]
    public void Property_NormalizeFrame_IsIdempotent_AndClean() =>
        PropertyCheck.ForAll(seed: 4201, GenerateFrame, frame =>
        {
            var once = StackFrames.NormalizeFrame(frame);
            StackFrames.NormalizeFrame(once).ShouldBe(once);
            if (once is not null)
            {
                once.Length.ShouldBeLessThanOrEqualTo(StackFrames.MaxLength);
                once.ShouldNotContain(" ");
                once.IndexOfAny(['<', '>', '|', '(', '\t', '\n']).ShouldBe(-1);
                once.ShouldNotStartWith(".");
                once.ShouldNotEndWith(".");
            }
        });

    [Fact]
    public void Property_LineNumbersAndPaths_DoNotChangeTheLocation() =>
        PropertyCheck.ForAll(seed: 4202, random => (random.Next(), random.Next()), seeds =>
        {
            var (first, expected) = DotNetFrame(new Random(seeds.Item1), new Random(seeds.Item2));
            var (second, _) = DotNetFrame(new Random(seeds.Item1), new Random(seeds.Item2 + 1));

            StackFrames.NormalizeFrame(first).ShouldBe(expected);
            StackFrames.NormalizeFrame(second).ShouldBe(expected);
        });

    /// <summary>
    /// A .NET frame whose shape comes from <paramref name="shape"/> and whose noise (line, path, state machine
    /// numbers) comes from <paramref name="noise"/>; also returns the location it must normalize to.
    /// </summary>
    private static (string Frame, string Expected) DotNetFrame(Random shape, Random noise)
    {
        var ns = shape.Pick(Namespaces);
        var type = shape.Pick(Types);
        var method = shape.Pick(Methods);
        var expected = $"{ns}.{type.Split('`')[0]}.{method}";
        var member = shape.Next(4) switch
        {
            0 => method,
            1 => $"<{method}>d__{noise.Next(100)}.MoveNext",
            2 => $"<>c__DisplayClass{noise.Next(20)}_{noise.Next(5)}.<{method}>b__{noise.Next(9)}",
            _ => $"<>c.<{method}>b__{noise.Next(20)}_{noise.Next(9)}",
        };
        var drive = noise.Chance(0.5) ? @"C:\build\agent" + noise.Next(9) + @"\src\" : "/home/runner/work/" + noise.Next(99) + "/src/";
        return ($"   at {ns}.{type}.{member}(String value, Int32 count) in {drive}{type}.cs:line {noise.Next(1, 5_000)}", expected);
    }

    private static string GenerateFrame(Random random)
    {
        if (random.Chance(0.3))
        {
            return random.Chars("abcXYZ019 .:<>()[]`$|/\\+-_@!", 0, 60);
        }

        var (frame, _) = DotNetFrame(random, random);
        return random.Next(4) switch
        {
            0 => frame,
            1 => $"at {random.Pick(Namespaces)}.lambda${random.Pick(Methods)}${random.Next(5)}(File.java:{random.Next(500)})",
            2 => $"at {(random.Chance(0.5) ? "async " : string.Empty)}{random.Pick(Methods)} (/app/{random.Pick(Methods)}.js:{random.Next(99)}:{random.Next(99)})",
            _ => $"{random.Pick(Namespaces)}.{random.Pick(Types)}[{random.Pick(Types)}]<{random.Pick(Types)}> + 0x{random.Next():x}",
        };
    }
}
