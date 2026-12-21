# crosslab

Command line for [CrossLab](https://github.com/vemuladheeraj/crosslab), the self-hosted browser and Android test lab.

```text
crosslab setup                                    install CrossLab on this computer with Docker
crosslab login --url https://crosslab.example.com
crosslab sessions create chrome --wait
crosslab artifacts download <session>
crosslab doctor                                   find out what is wrong
```

`crosslab help` lists everything. In CI, set `CROSSLAB_URL` and `CROSSLAB_API_KEY` instead of logging in.
