# Extracts the release zip and runs host_test's vise-menu scenario against it.
#   cmake -DPACKAGE=<zip> -DHOST_TEST=<exe> -DFAKE_CORE=<dll> -DWORK=<dir> -P run_package_test.cmake
file(REMOVE_RECURSE "${WORK}/package")
file(ARCHIVE_EXTRACT INPUT "${PACKAGE}" DESTINATION "${WORK}/package")
file(MAKE_DIRECTORY "${WORK}/run")
execute_process(
    COMMAND "${HOST_TEST}" "${WORK}/package/plugins/vise-dotnet.asi" "${WORK}/package" "${WORK}/run"
            vise-menu "${FAKE_CORE}"
    RESULT_VARIABLE result)
if(NOT result STREQUAL "0")
    message(FATAL_ERROR "host_test failed: ${result}")
endif()
