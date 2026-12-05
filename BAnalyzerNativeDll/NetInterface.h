//Copyright (c) 2025 Denys Dragunov, dragunovdenis@gmail.com
//Permission is hereby granted, free of charge, to any person obtaining a copy
//of this software and associated documentation files(the "Software"), to deal
//in the Software without restriction, including without limitation the rights
//to use, copy, modify, merge, publish, distribute, sublicense, and /or sell
//copies of the Software, and to permit persons to whom the Software is furnished
//to do so, subject to the following conditions :

//The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

//THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED,
//INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A
//PARTICULAR PURPOSE AND NONINFRINGEMENT.IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT
//HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION
//OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE
//SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

#pragma once
#include <RNN.h>

using namespace BAnalyzerNative;

extern "C"
{
	/// <summary>
	/// Returns a pointer to a recurrent neural net constructed according to the given set of parameters.
	///	Returns "null" if fails.
	/// </summary>
	__declspec(dllexport) RNN* RnnConstruct(const int time_depth,
		const int layer_item_sizes_count, const int* layer_item_sizes);

	/// <summary>
	/// Returns size of a single input time-point item of the net represented with <paramref name="net_ptr"/>.
	///	Returns "-1" size in case of failure.
	/// </summary>
	__declspec(dllexport) int RnnGetInputItemSize(const RNN* net_ptr);

	/// <summary>
	/// Returns size of a single output time-point item of the net represented with <paramref name="net_ptr"/>.
	///	Returns "-1" size in case of failure.
	/// </summary>
	__declspec(dllexport) int RnnGetOutputItemSize(const RNN* net_ptr);

	/// <summary>
	/// Returns number of layers in the net represented with <paramref name="net_ptr"/>.
	///	Returns "-1" in case of failure.
	/// </summary>
	__declspec(dllexport) int RnnGetLayerCount(const RNN* net_ptr);

	/// <summary>
	/// Returns recurrence depth the net represented with <paramref name="net_ptr"/>.
	/// Returns "-1" in case of failure.
	/// </summary>
	__declspec(dllexport) int RnnGetDepth(const RNN* net_ptr);

	/// <summary>
	/// Delegate to acquire an unmanaged array from the caller side.
	/// </summary>
	typedef void (*GetArrayCallBack)(const int size, const double* arr);

	/// <summary>
	/// Evaluated neural net at the given <paramref name="input"/>.
	///	Returns "true" if succeeded.
	/// </summary>
	__declspec(dllexport) bool RnnEvaluate(const RNN* net_ptr,
		const int size, const double* input, const GetArrayCallBack get_result_callback);

	/// <summary>
	/// Evaluated neural net at the given <paramref name="input_aggregate"/>.
	///	Returns "true" if succeeded.
	/// </summary>
	__declspec(dllexport) bool RnnBatchTrain(RNN* net_ptr,
		const int in_aggregate_size, const double* input_aggregate, const int ref_aggregate_size,
		const double* reference_aggregate, const double learning_rate);

	/// <summary>
	/// Frees the given pointer to a net.
	///	Returns "true" if succeeded.
	/// </summary>
	__declspec(dllexport) bool RnnFree(const RNN* net_ptr);

	/// <summary>
	/// Returns "true" if the DLL is compiled against "single" precision arithmetics.
	/// </summary>
	__declspec(dllexport) bool IsSinglePrecision();

	/// <summary>
	/// Returns a pointer to a recurrent neural net constructed according to the given set of parameters.
	///	Returns "null" if fails.
	/// </summary>
	/// <param name="activation_ids">Activation function identifiers (one per actual layer, i.e.,
	/// "layer_item_sizes_count - 1" items); "null" means "SIGMOID" for all the layers.</param>
	/// <param name="gradient_clip">Gradient clipping threshold (non-positive value disables clipping).</param>
	/// <param name="rec_weight_scale">Scaling factor of the initial recurrent weights.</param>
	/// <param name="seed">Seed of the random generator used to initialize weights.</param>
	/// <param name="use_seed">If "false" a random seed is used and <paramref name="seed"/> is ignored.</param>
	__declspec(dllexport) RNN* RnnConstructEx(const int time_depth,
		const int layer_item_sizes_count, const int* layer_item_sizes, const int* activation_ids,
		const double gradient_clip, const double rec_weight_scale, const unsigned int seed, const bool use_seed);

	/// <summary>
	/// Runs a single batch-training iteration with the given cost function and L2 regularization factor.
	///	Returns "true" if succeeded.
	/// </summary>
	__declspec(dllexport) bool RnnBatchTrainEx(RNN* net_ptr,
		const int in_aggregate_size, const double* input_aggregate, const int ref_aggregate_size,
		const double* reference_aggregate, const double learning_rate, const double reg_factor,
		const int cost_function_id);

	/// <summary>
	/// Evaluates the net at <paramref name="sample_count"/> inputs and writes
	/// the results into the caller-allocated <paramref name="output"/> buffer.
	///	Returns "true" if succeeded.
	/// </summary>
	__declspec(dllexport) bool RnnEvaluateBatch(const RNN* net_ptr, const int sample_count,
		const int in_size, const double* input, const int out_size, double* output);

	/// <summary>
	/// Delegate to acquire an unmanaged byte array from the caller side.
	/// </summary>
	typedef void (*GetByteArrayCallBack)(const int size, const unsigned char* arr);

	/// <summary>
	/// Serializes the given net (message-pack format) and passes the result to the given callback.
	///	Returns "true" if succeeded.
	/// </summary>
	__declspec(dllexport) bool RnnSerialize(const RNN* net_ptr, const GetByteArrayCallBack get_result_callback);

	/// <summary>
	/// Returns a pointer to a recurrent neural net deserialized from the given data.
	///	Returns "null" if fails.
	/// </summary>
	__declspec(dllexport) RNN* RnnDeserialize(const int size, const unsigned char* data);

	/// <summary>
	/// Delegate to acquire an unmanaged (null-terminated) string from the caller side.
	/// </summary>
	typedef void (*GetStringCallBack)(const char* str);

	/// <summary>
	/// Passes the message of the last error that occurred in the current thread to the given callback.
	/// </summary>
	__declspec(dllexport) void RnnGetLastError(const GetStringCallBack get_result_callback);
}
