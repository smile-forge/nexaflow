namespace Nexaflow.Tests.Fixtures;

/// <summary>
/// Source/config fixtures for the editor's syntax highlighting: one small, valid file per supported
/// language/format. They drive the highlighting-registry unit tests (extension → engine) and the
/// tree-sitter parse tests (the C# sample). Canonical text samples — LF, UTF-8, no BOM.
/// </summary>
internal sealed class CodeSamples : ISampleSet
{
    public string SubDirectory => "code";

    public IReadOnlyList<SampleFile> Files { get; } =
    [
        SampleFile.Text("hello.cs",
            """
            using System;
            using System.Collections.Generic;
            using System.Linq;

            namespace Demo;

            /// <summary>Something that can be greeted.</summary>
            public interface IGreeter
            {
                string Greet(string name);
            }

            public abstract class GreeterBase : IGreeter
            {
                protected int Count { get; private set; }
                public event EventHandler? Greeted;

                public abstract string Greet(string name);

                protected void OnGreeted()
                {
                    Count++;
                    Greeted?.Invoke(this, EventArgs.Empty);
                }
            }

            public sealed class Greeter : GreeterBase
            {
                private readonly string _prefix;
                public Greeter(string prefix = "Hello") => _prefix = prefix;

                public override string Greet(string name)
                {
                    OnGreeted();
                    return $"{_prefix}, {name}!";
                }

                public IEnumerable<string> GreetAll(IEnumerable<string> names) => names.Select(Greet);

                public sealed record Result(string Text, int Index);
            }

            public static class Program
            {
                public static void Main() => Console.WriteLine(new Greeter().Greet("world"));
            }
            """),

        SampleFile.Text("app.js",
            """
            // Sample JavaScript.
            const greet = (name) => `Hello, ${name}!`;
            function main() {
                console.log(greet("world"));
            }
            main();
            """),

        SampleFile.Text("types.ts",
            """
            // Sample TypeScript.
            interface Greeter { greet(name: string): string; }
            const g: Greeter = { greet: (name) => `Hello, ${name}!` };
            console.log(g.greet("world"));
            """),

        SampleFile.Text("main.py",
            """
            # Sample Python.
            from __future__ import annotations

            import math
            from dataclasses import dataclass
            from typing import Iterable


            @dataclass
            class Point:
                x: float
                y: float

                def distance_to(self, other: "Point") -> float:
                    return math.hypot(self.x - other.x, self.y - other.y)


            class Shape:
                def __init__(self, name: str) -> None:
                    self._name = name

                @property
                def name(self) -> str:
                    return self._name

                def area(self) -> float:
                    raise NotImplementedError


            class Circle(Shape):
                def __init__(self, radius: float) -> None:
                    super().__init__("circle")
                    self.radius = radius

                def area(self) -> float:
                    return math.pi * self.radius ** 2


            def total_area(shapes: Iterable[Shape]) -> float:
                return sum(s.area() for s in shapes)


            if __name__ == "__main__":
                print(total_area([Circle(1.0), Circle(2.0)]))
            """),

        SampleFile.Text("config.ini",
            """
            ; Sample INI configuration.
            [server]
            host = localhost
            port = 8080

            [logging]
            level = info
            """),

        SampleFile.Text("settings.xml",
            """
            <?xml version="1.0" encoding="utf-8"?>
            <settings>
              <!-- Sample XML. -->
              <server host="localhost" port="8080" />
              <logging level="info" />
            </settings>
            """),

        SampleFile.Text("styles.css",
            """
            /* Sample CSS. */
            :root { --accent: #00aa77; }
            body { margin: 0; color: var(--accent); font-family: sans-serif; }
            .button:hover { opacity: 0.8; }
            """),

        SampleFile.Text("page.html",
            """
            <!DOCTYPE html>
            <html lang="en">
            <head><meta charset="utf-8"><title>Sample</title></head>
            <body>
              <h1>Hello</h1>
              <p>Sample HTML for highlighting.</p>
            </body>
            </html>
            """),

        // ── Embedded languages — each hosts another language the editor now injects (see LanguageInjections). ──

        // HTML with inline <style> (css) and <script> (javascript).
        SampleFile.Text("embedded.html",
            """
            <!DOCTYPE html>
            <html lang="en">
            <head>
              <style>
                body { margin: 0; color: #222; }
                .accent { color: #00aa77; }
              </style>
            </head>
            <body>
              <h1 class="accent">Embedded</h1>
              <script>
                function greet(name) {
                  return `Hello, ${name}!`;
                }
                console.log(greet("world"));
              </script>
            </body>
            </html>
            """),

        // Ruby with heredocs: SQL (no grammar → plain), HTML (injected), and nested ERB (ruby + html).
        SampleFile.Text("heredocs.rb",
            """
            # Ruby with embedded languages in heredocs.
            require "erb"

            module Reporting
              class Report
                attr_reader :users

                def initialize(users)
                  @users = users
                end

                def query
                  <<~SQL
                    SELECT id, name FROM users WHERE active = true
                  SQL
                end

                def style
                  <<~CSS
                    .report { color: #222; }
                    .report h1 { font-weight: 600; }
                  CSS
                end

                # A heredoc tagged ERB embeds a template that is itself Ruby-in-HTML.
                def template
                  <<~ERB
                    <h1>Users</h1>
                    <ul>
                    <% @users.each do |u| %>
                      <li><%= u.name %> (<%= u.id %>)</li>
                    <% end %>
                    </ul>
                  ERB
                end
              end
            end
            """),

        // ERB: html content + ruby in <% %> blocks.
        SampleFile.Text("template.erb",
            """
            <h1><%= @title %></h1>
            <ul>
            <% @items.each do |item| %>
              <li><%= item.name %></li>
            <% end %>
            </ul>
            """),

        // Razor: html markup + C# in @code.
        SampleFile.Text("Counter.razor",
            """
            <h1>Counter</h1>
            <p>Current count: @count</p>
            <button @onclick="Increment">Click me</button>

            @code {
                private int count = 0;
                private void Increment() { count++; }
            }
            """),

        // PHP: html text + php code.
        SampleFile.Text("index.php",
            """
            <!DOCTYPE html>
            <html>
            <body>
            <?php
            function greet($name) {
                return "Hello, $name!";
            }
            echo "<h1>" . greet("world") . "</h1>";
            ?>
            </body>
            </html>
            """),

        // Jinja: html + python in {{ }} / {% %} (no jinja grammar; html alias + text scan).
        SampleFile.Text("home.jinja",
            """
            <ul>
            {% for user in users %}
              <li>{{ user.name }} — {{ user.email }}</li>
            {% endfor %}
            </ul>
            """),

        // JavaScript with a GraphQL tagged template (site detected; rendered once a graphql grammar ships).
        SampleFile.Text("query.js",
            """
            import { gql } from "@apollo/client";

            const GET_USER = gql`
              query GetUser($id: ID!) {
                user(id: $id) { id name email }
              }
            `;

            export async function fetchUser(client, id) {
              const { data } = await client.query({ query: GET_USER, variables: { id } });
              return data.user;
            }

            export function formatUser(user) {
              return `${user.name} <${user.email}>`;
            }
            """),

        // ── Systems / JVM languages (structure extractor) ──

        SampleFile.Text("point.rs",
            """
            // Sample Rust.
            use std::fmt;

            pub struct Point { pub x: i32, pub y: i32 }

            pub trait Shape { fn area(&self) -> f64; }

            impl Point {
                pub fn new(x: i32, y: i32) -> Self { Point { x, y } }
            }

            impl Shape for Point {
                fn area(&self) -> f64 { 0.0 }
            }
            """),

        SampleFile.Text("widget.cpp",
            """
            // Sample C++.
            #include <string>

            namespace ui {
            class Widget {
            public:
                Widget(int id);
                int id() const { return id_; }
            private:
                int id_;
            };
            }
            """),

        SampleFile.Text("Greeter.java",
            """
            // Sample Java.
            package com.example;

            public class Greeter {
                private final String name;
                public Greeter(String name) { this.name = name; }
                public String greet() { return "Hello, " + name + "!"; }
            }
            """),

// ── More of the extensions the file map opens: each a small, valid file of its kind ──

SampleFile.Text("shape.cc", "// Sample C++ (.cc).\n#include <cmath>\n\nnamespace geo {\ndouble area(double r) { return M_PI * r * r; }\n}\n"),
SampleFile.Text("shape.cxx", "// Sample C++ (.cxx).\n#include <vector>\n\nint sum(const std::vector<int>& v) {\n    int total = 0;\n    for (int x : v) total += x;\n    return total;\n}\n"),
SampleFile.Text("shape.hh", "// Sample C++ header (.hh).\n#pragma once\n\nnamespace geo {\nstruct Point { double x, y; };\n}\n"),
SampleFile.Text("named.hpp", "// Sample C++ header (.hpp).\n#pragma once\n#include <string>\n\nclass Named {\npublic:\n    explicit Named(std::string n) : name_(std::move(n)) {}\n    const std::string& name() const { return name_; }\nprivate:\n    std::string name_;\n};\n"),
SampleFile.Text("twice.hxx", "// Sample C++ header (.hxx).\n#pragma once\n\ntemplate <typename T>\nT twice(T value) { return value + value; }\n"),
SampleFile.Text("clamp.ipp", "// Sample C++ inline implementation (.ipp).\n#pragma once\n\ntemplate <typename T>\ninline T clamp01(T v) { return v < 0 ? 0 : (v > 1 ? 1 : v); }\n"),
SampleFile.Text("stem.cjs", "// Sample CommonJS module.\nconst path = require('path');\n\nfunction stem(file) {\n  return path.basename(file, path.extname(file));\n}\n\nmodule.exports = { stem };\n"),
SampleFile.Text("greet.mjs", "// Sample ES module.\nexport const greet = (name) => `Hello, ${name}!`;\n\nexport default function main() {\n  console.log(greet('world'));\n}\n"),
SampleFile.Text("button.jsx", "// Sample React component.\nimport React from 'react';\n\nexport function Button({ label, onPress }) {\n  return <button className=\"primary\" onClick={onPress}>{label}</button>;\n}\n"),
SampleFile.Text("size.cts", "// Sample CommonJS TypeScript.\nimport fs = require('fs');\n\nexport function size(file: string): number {\n  return fs.statSync(file).size;\n}\n"),
SampleFile.Text("greet.mts", "// Sample ES module TypeScript.\nexport interface Greeting { text: string; }\n\nexport function greet(name: string): Greeting {\n  return { text: `Hello, ${name}!` };\n}\n"),
SampleFile.Text("squares.csx", "// Sample C# script.\nusing System.Linq;\n\nvar squares = Enumerable.Range(1, 5).Select(n => n * n);\nConsole.WriteLine(string.Join(\", \", squares));\n"),
SampleFile.Text("Index.cshtml", "@page\n@model IndexModel\n@{\n    ViewData[\"Title\"] = \"Home\";\n}\n<h1>@ViewData[\"Title\"]</h1>\n<ul>\n@foreach (var item in Model.Items)\n{\n    <li>@item.Name</li>\n}\n</ul>\n"),
SampleFile.Text("index.phtml", "<?php $title = 'Home'; ?>\n<!DOCTYPE html>\n<html>\n<head><title><?= htmlspecialchars($title) ?></title></head>\n<body>\n<?php foreach (['one', 'two'] as $item): ?>\n  <p><?= $item ?></p>\n<?php endforeach; ?>\n</body>\n</html>\n"),
SampleFile.Text("window.pyw", "# Sample windowed Python.\nimport tkinter as tk\n\n\ndef main() -> None:\n    root = tk.Tk()\n    tk.Label(root, text=\"Hello\").pack()\n    root.mainloop()\n\n\nif __name__ == \"__main__\":\n    main()\n"),
SampleFile.Text("window.rbw", "# Sample windowed Ruby.\nrequire 'tk'\n\nroot = TkRoot.new { title 'Hello' }\nTkLabel.new(root) { text 'Hello, world'; pack }\nTk.mainloop\n"),
SampleFile.Text("tasks.rake", "# Sample Rake tasks.\ndesc 'Run the tests'\ntask :test do\n  ruby '-e', 'puts :ok'\nend\n\ntask default: :test\n"),
SampleFile.Text("config.ru", "# Sample Rack configuration.\nrequire 'rack'\n\napp = ->(env) { [200, { 'content-type' => 'text/plain' }, ['Hello']] }\nrun app\n"),
SampleFile.Text("sample.gemspec", "# Sample gem specification.\nGem::Specification.new do |spec|\n  spec.name    = 'sample'\n  spec.version = '0.1.0'\n  spec.summary = 'A sample gem'\n  spec.authors = ['Nexaflow']\n  spec.files   = Dir['lib/**/*.rb']\nend\n"),
SampleFile.Text("list.j2", "{# Sample Jinja template (.j2). #}\n<ul>\n{% for item in items %}\n  <li>{{ item.name | title }}</li>\n{% else %}\n  <li>Nothing yet</li>\n{% endfor %}\n</ul>\n"),
SampleFile.Text("page.jinja2", "{# Sample Jinja template (.jinja2). #}\n{% extends \"base.html\" %}\n{% block content %}\n  <h1>{{ title }}</h1>\n  {% if user %}<p>Hello, {{ user.name }}.</p>{% endif %}\n{% endblock %}\n"),
SampleFile.Text("short.htm", "<!DOCTYPE html>\n<html>\n<head><meta charset=\"utf-8\"><title>An .htm page</title></head>\n<body><h1>Hello</h1><p>A page saved with the short extension.</p></body>\n</html>\n"),
SampleFile.Text("included.shtml", "<!DOCTYPE html>\n<html>\n<head><meta charset=\"utf-8\"><title>A server-side include page</title></head>\n<body>\n<!--#include virtual=\"/header.html\" -->\n<h1>Hello</h1>\n<p>Last changed: <!--#echo var=\"LAST_MODIFIED\" --></p>\n</body>\n</html>\n"),
SampleFile.Text("strict.xhtml", "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<!DOCTYPE html>\n<html xmlns=\"http://www.w3.org/1999/xhtml\" xml:lang=\"en\">\n<head><title>An XHTML page</title></head>\n<body><h1>Hello</h1><p>Well-formed XML as HTML.</p></body>\n</html>\n"),
SampleFile.Text("example.url", "[InternetShortcut]\nURL=https://example.com/\n"),
    ];
}
