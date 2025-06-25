1- install the refitter cli: `dotnet tool install --global Refitter`
2- open the SDK project in command line
3- generate the refit interface : `refitter --settings-file ./.refitter`
4- some manual changes has been added to the generated code, if you were to regenerate the docker client, you must keep those changes