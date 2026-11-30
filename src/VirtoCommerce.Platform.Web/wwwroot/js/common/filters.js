angular.module('platformWebApp')
    // A translation key, such as 'platform.blades.module-detail.title'. angular-translate runs an id it does not find
    // through $interpolate, so text from data (a contact name) passed as an id would run '{{ ... }}' as an expression.
    // A key has no '{', so it is safe to pass whether it is in the table or not.
    .constant('platformWebApp.translationKeyPattern', /^[\w.-]+$/)
    // For text that is either a translation key or data, such as a blade title: translates a key, returns anything else as is
    .filter('translateKey', ['$translate', 'platformWebApp.translationKeyPattern', function ($translate, translationKeyPattern) {
        var filter = function (value, interpolateParams) {
            if (!angular.isString(value) || !translationKeyPattern.test(value)) {
                return value;
            }
            return $translate.instant(value, angular.isObject(interpolateParams) ? interpolateParams : undefined);
        };
        // the translation table loads after the first render, as with the translate filter
        filter.$stateful = true;
        return filter;
    }])
    .filter('boolToValue', function () {
        return function (input, trueValue, falseValue) {
            return input ? trueValue : falseValue;
        };
    })
    .filter('slice', function () {
        return function (arr, start, end) {
            return (arr || []).slice(start, end);
        };
    })
    .filter('readablesize', function () {
        return function (input) {
            if (!input)
                return null;

            var sizes = ["Bytes", "KB", "MB", "GB", "TB"];
            var order = 0;
            while (input >= 1024 && order + 1 < sizes.length) {
                order++;
                input = input / 1024;
            }
            return Math.round(input) + ' ' + sizes[order];
        };
    })
    // translate the given properties in the input array
    .filter('translateArray', ['$translate', 'platformWebApp.translationKeyPattern', function ($translate, translationKeyPattern) {
        return function (inputArray, propertiesList) {
            _.each(inputArray, function (inputItem) {
                _.each(propertiesList, function (prop) {
                    if (angular.isString(inputItem[prop]) && translationKeyPattern.test(inputItem[prop])) {
                        var translateKey = inputItem[prop].toLowerCase();
                        var result = $translate.instant(translateKey);
                        if (result !== translateKey) inputItem[prop] = result;
                    }
                });
            });
            return inputArray;
        }
    }])
    // translation with fall-back value if key not found
    .filter('fallbackTranslate', ['$translate', 'platformWebApp.translationKeyPattern', function ($translate, translationKeyPattern) {
        return function (translateKey, fallbackValue) {
            if (!angular.isString(translateKey) || !translationKeyPattern.test(translateKey)) {
                return fallbackValue;
            }
            var result = $translate.instant(translateKey);
            return result === translateKey ? fallbackValue : result;
        };
    }]);