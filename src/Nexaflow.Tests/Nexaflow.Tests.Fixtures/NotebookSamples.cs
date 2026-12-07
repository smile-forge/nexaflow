namespace Nexaflow.Tests.Fixtures;

/// <summary>
/// Jupyter notebook fixtures for the Notebook feature: a small <c>.ipynb</c> with markdown + multi-line code
/// cells (the array-of-lines source format Jupyter writes) and the outputs a run leaves — printed text, a drawn
/// chart with its text stand-in, an error in IPython's terminal colours — plus a raw cell and prose enough to
/// scroll, so the cell viewer, its outputs and the per-cell outline have real structure to render.
/// </summary>
internal sealed class NotebookSamples : ISampleSet
{
    public string SubDirectory => "notebook";

    public IReadOnlyList<SampleFile> Files { get; } =
    [
        SampleFile.Text("notebook.ipynb",
            """
            {
             "cells": [
              {"cell_type": "markdown", "source": ["# Circles\n", "\n", "A tiny sample notebook.\n"], "metadata": {}},
              {"cell_type": "code", "metadata": {}, "outputs": [], "execution_count": 1, "source": [
                 "import math\n",
                 "\n",
                 "class Circle:\n",
                 "    def __init__(self, radius):\n",
                 "        self.radius = radius\n",
                 "\n",
                 "    def area(self):\n",
                 "        return math.pi * self.radius ** 2\n"
              ]},
              {"cell_type": "markdown", "source": ["## Helpers\n"], "metadata": {}},
              {"cell_type": "code", "metadata": {}, "outputs": [], "execution_count": 2, "source": [
                 "def total_area(circles):\n",
                 "    return sum(c.area() for c in circles)\n"
              ]},
              {"cell_type": "markdown", "source": ["## Results\n", "\n", "The areas of a few circles, printed and then drawn.\n"], "metadata": {}},
              {"cell_type": "code", "metadata": {}, "execution_count": 3, "source": [
                 "circles = [Circle(r) for r in (1, 2, 3, 2.5)]\n",
                 "print(f'total area: {total_area(circles):.2f}')\n"
               ],
               "outputs": [{"output_type": "stream", "name": "stdout", "text": ["total area: 63.62\n"]}]},
              {"cell_type": "code", "metadata": {}, "execution_count": 4, "source": ["plot_areas(circles)\n"],
               "outputs": [{"output_type": "display_data", "metadata": {},
                            "data": {"text/plain": ["<Figure size 640x480 with 1 Axes>"],
                                     "image/png": "iVBORw0KGgoAAAANSUhEUgAAAKAAAABaCAYAAAA/xl1SAAAAAXNSR0IArs4c6QAAAARnQU1BAACxjwv8YQUAAAAJcEhZcwAADsMAAA7DAcdvqGQAAAMxSURBVHhe7dKxjVVREATRHwY5gYkgFRIgkbU2MFLABr9wemZV7+qiPlI7bdfrT9VBLx5VT2qAdVQDrKMaYB3VAOuoBlhHNcA6qgHWUQ2wjmqAdVQDrKMaYB3VAOuoBlhHNUDR17fPj+xmDVDEUKzdrAGKGIq1mzVAEUOxdrMGKGIo1m7WAEUMxdrNGqCIoVi7WQMUMRRrN2uAIoZi7WYNUMRQrN2sAYoYirWbNUARQ7F2swYoYijWbtYARQzF2s0aoIihWLvZfxXg75+fHlmKoVi7WQNcLMVQrN2sAS6WYijWbtYAF0sxFGs3a4CLpRiKtZs1wMVSDMXazRrgYimGYu1mDXCxFEOxdrMGuFiKoVi7WQNcLMVQrN2sAS6WYijWUr++f3tkEw1wsRRDsZZiKNYmGuBiKYZiLcVQrE00wMVSDMVaiqFYm2iAi6UYirUUQ7E20QAXSzEUaymGYm2iAS6WYijWUgzF2kQDXCzFUKylGIq1iQa4WIqhWEsxFGsTDXCxFEOxlmIo1iYa4GIphmItxVCsTTTAxVIMxVqKoVibaICLpRiKtRRDsTbRABdLMRRrKYZibaIBLpZiKNZSDMXaxIcC/PLj/ZGlGIq1FEOxlmIo1iYa4GIphmItxVCsTTTAxVIMxVqKoVibaICLpRiKtRRDsTbRABdLMRRrKYZibaIBLpZiKNZSDMXaRANcLMVQrKUYirWJBrhYiqFYSzEUaxMNcLEUQ7GWYijWJhrgYimGYi3FUKxNNMDFUgzFWoqhWJtogIulGIq1FEOxNtEAF0sxFGsphmJtogEulmIo1lIMxdpEA1wsxVCspRiKtYkGuFiKoVhLMRRrEw1wsRRDsZZiKNYmGuBiKYZiLcVQrE00wMVSDMVaiqFYm2iAi6UYirUUQ7E20QAXSzEUaymGYm2iAS6WYijWUgzF2kQDXCzFUKylGIq1iQa4WIqhWEsxFGsTDXCxFEOxlmIo1iYa4GIphmItxVCsTTTAxVIMxVqKoVibaICLpRiKtRRDsTbRABdLMRRrKYZibaIBLpZiKNZSDMXaRBzg6/Xqug+P/n2qHtQA66gGWEc1wDrqLzU48DOaH5KFAAAAAElFTkSuQmCC"}}]},
              {"cell_type": "code", "metadata": {}, "execution_count": 5, "source": ["Circle(1).area() / 0\n"],
               "outputs": [{"output_type": "error", "ename": "ZeroDivisionError", "evalue": "float division by zero",
                            "traceback": ["\u001b[0;31m---------------------------------------------------------------------------\u001b[0m\n",
                                          "\u001b[0;31mZeroDivisionError\u001b[0m: float division by zero"]}]},
              {"cell_type": "raw", "source": ["Raw cells are shown exactly as written: *not* markdown.\n"], "metadata": {}},
              {"cell_type": "markdown", "source": ["## Notes\n", "\n",
                 "A notebook is read in order, each cell building on the ones above it.\n", "\n",
                 "- The outline beside the cells lists what each code cell declares.\n",
                 "- Choosing a line in it brings that cell to the top of the page.\n", "\n",
                 "Outputs are stored with the cell that made them, so they are shown without running anything.\n"], "metadata": {}}
             ],
             "metadata": {"kernelspec": {"language": "python", "name": "python3"}},
             "nbformat": 4,
             "nbformat_minor": 5
            }
            """),
    ];
}
